@description('Azure region for all resources.')
param location string = resourceGroup().location

@description('Short prefix used to name resources, e.g. "casetriage".')
@minLength(3)
@maxLength(16)
param namePrefix string = 'casetriage'

@description('Container image reference, e.g. <acrLoginServer>/case-triage-mcp:1.0.0. Push the image before deploying.')
param containerImage string

@description('Security posture for the MCP endpoint.')
@allowed([ 'None', 'ApiKey', 'EntraJwt' ])
param securityMode string = 'ApiKey'

@description('API key value when securityMode == ApiKey. Stored as a Container App secret.')
@secure()
param apiKey string = ''

@description('Entra authority when securityMode == EntraJwt, e.g. https://login.microsoftonline.com/<tenantId>/v2.0')
param entraAuthority string = ''

@description('Expected token audience when securityMode == EntraJwt.')
param entraAudience string = ''

@description('Min and max replica count for HTTP autoscaling.')
param minReplicas int = 1
param maxReplicas int = 5

var acrName = toLower('${namePrefix}acr${uniqueString(resourceGroup().id)}')
var lawName = '${namePrefix}-law'
var envName = '${namePrefix}-cae'
var identityName = '${namePrefix}-id'
var appName = '${namePrefix}-mcp'
var acrPullRoleId = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '7f951dda-4ed3-4680-a7ca-43fe172d538d')

resource law 'Microsoft.OperationalInsights/workspaces@2023-09-01' = {
  name: lawName
  location: location
  properties: {
    sku: { name: 'PerGB2018' }
    retentionInDays: 30
  }
}

resource acr 'Microsoft.ContainerRegistry/registries@2023-11-01-preview' = {
  name: acrName
  location: location
  sku: { name: 'Standard' }
  properties: {
    adminUserEnabled: false
  }
}

resource identity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: identityName
  location: location
}

// Let the app's managed identity pull images from ACR (no admin credentials).
resource acrPull 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(acr.id, identity.id, acrPullRoleId)
  scope: acr
  properties: {
    principalId: identity.properties.principalId
    roleDefinitionId: acrPullRoleId
    principalType: 'ServicePrincipal'
  }
}

resource env 'Microsoft.App/managedEnvironments@2024-03-01' = {
  name: envName
  location: location
  properties: {
    appLogsConfiguration: {
      destination: 'log-analytics'
      logAnalyticsConfiguration: {
        customerId: law.properties.customerId
        sharedKey: law.listKeys().primarySharedKey
      }
    }
  }
}

resource app 'Microsoft.App/containerApps@2024-03-01' = {
  name: appName
  location: location
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: { '${identity.id}': {} }
  }
  properties: {
    managedEnvironmentId: env.id
    configuration: {
      activeRevisionsMode: 'Single'
      ingress: {
        external: true
        targetPort: 8080
        transport: 'auto'
        // MCP streamable HTTP keeps long-lived responses; allow generous timeouts.
        stickySessions: { affinity: 'none' }
      }
      registries: [
        {
          server: acr.properties.loginServer
          identity: identity.id
        }
      ]
      secrets: securityMode == 'ApiKey' ? [
        { name: 'mcp-api-key', value: apiKey }
      ] : []
    }
    template: {
      containers: [
        {
          name: 'mcp'
          image: containerImage
          resources: { cpu: json('0.5'), memory: '1Gi' }
          env: concat([
            { name: 'Security__Mode', value: securityMode }
            { name: 'Security__Authority', value: entraAuthority }
            { name: 'Security__Audience', value: entraAudience }
          ], securityMode == 'ApiKey' ? [
            { name: 'Security__ApiKeys__0', secretRef: 'mcp-api-key' }
          ] : [])
          probes: [
            {
              type: 'Liveness'
              httpGet: { path: '/health', port: 8080 }
              initialDelaySeconds: 5
              periodSeconds: 30
            }
            {
              type: 'Readiness'
              httpGet: { path: '/health', port: 8080 }
              initialDelaySeconds: 3
              periodSeconds: 10
            }
          ]
        }
      ]
      scale: {
        minReplicas: minReplicas
        maxReplicas: maxReplicas
        rules: [
          {
            name: 'http-scale'
            http: { metadata: { concurrentRequests: '50' } }
          }
        ]
      }
    }
  }
}

@description('The public MCP endpoint to register in Copilot Studio.')
output mcpEndpoint string = 'https://${app.properties.configuration.ingress.fqdn}/mcp'

@description('ACR login server. Tag and push your image here before deploying.')
output acrLoginServer string = acr.properties.loginServer

@description('Health endpoint for quick verification.')
output healthEndpoint string = 'https://${app.properties.configuration.ingress.fqdn}/health'
