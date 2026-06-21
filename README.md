# Case Triage MCP Server — E2E build for Copilot Studio agent workflows

A custom **C# / .NET MCP server** that exposes deterministic, explainable **case-triage**
and **SLA** tools over **Streamable HTTP**, ready to register in **Microsoft Copilot Studio**
and orchestrate as a **deterministic step inside an agent workflow** — alongside the
first-party **Dataverse** and **Dynamics 365 ERP** MCP servers.

This is the code companion for the blog *"From `dotnet new` to a Governed Workflow Step."*
The premise: the first-party Dataverse/Dynamics MCP servers give an agent the *raw* case
record; they do **not** encode your proprietary prioritization and SLA policy. That logic
belongs in a server you own — deterministic, versioned, unit-tested, and reusable across
every agent and workflow in the tenant.

---

## What's in the box

```
CaseTriageMcp/
├─ src/CaseTriage.McpServer/        # the MCP server (ASP.NET Core, net8.0)
│  ├─ Program.cs                    # MCP streamable-HTTP wiring, DI, 3 security modes, health
│  ├─ Tools/                        # [McpServerTool] surface Copilot Studio discovers
│  ├─ Services/                     # proprietary triage + SLA engines (pure, testable)
│  ├─ Models/                       # typed tool inputs/outputs with [Description] metadata
│  ├─ Security/                     # API-key middleware (+ Entra JWT path in Program.cs)
│  └─ Configuration/                # bindable policy options (weights, SLA targets, calendar)
├─ test/CaseTriage.Tests/           # xUnit tests for the engines (8 tests)
├─ test/smoke-tests.sh              # raw JSON-RPC handshake: initialize → tools/list → tools/call
└─ deploy/
   ├─ Dockerfile                    # multi-stage, non-root, port 8080
   ├─ main.bicep                    # Container Apps + ACR + Log Analytics + UAMI/AcrPull
   └─ connector/apiDefinition.swagger.yaml   # OpenAPI 2.0 for the Power Platform custom connector
```

### The three tools

| Tool | Purpose |
|------|---------|
| `triage_case` | Weighted, **explainable** priority score (0–100), band (P1–P4), routing queue, per-factor breakdown. |
| `evaluate_sla` | First-response & resolution clocks vs tier/severity targets; OnTrack/AtRisk/Breached; 24×7 or business-hours. |
| `describe_triage_policy` | Returns the active weights and thresholds so an agent can *explain how* a score was produced. |

---

## Why these choices (the enterprise-scale rationale)

- **Streamable HTTP, stateless.** `WithHttpTransport(http => http.Stateless = true)` means any
  replica can serve any request — no session affinity. The Container App scales horizontally on
  HTTP concurrency. SSE is deprecated and **not** supported by Copilot Studio, so Streamable HTTP
  is the only correct remote transport.
- **Deterministic + explainable.** Every result carries a `policyVersion` and a per-factor
  breakdown. That's what makes the output safe to put *behind a workflow step* with audit and DLP,
  rather than relying on a model to "decide" priority non-deterministically.
- **Pure engines.** `CasePriorityEngine` and `SlaCalculator` are side-effect-free and injected via
  DI, so they unit-test trivially and there's no shared mutable state to bottleneck under load.
- **Config binds as a list, not a colon-keyed dictionary.** .NET configuration treats `:` as a key
  delimiter, so SLA targets are bound from a typed array (`SlaPolicy:Targets`), not a
  `"Tier:Severity"` dictionary that would silently never bind.

---

## 1. Prerequisites

- .NET 8 SDK (LTS). Bump `<TargetFramework>` to `net10.0` once your build agents/base images are on
  the .NET 10 SDK — the MCP SDK targets `netstandard2.0` so it runs on 8/9/10.
- Azure CLI (`az`) and an Azure subscription, for deployment.
- A Copilot Studio environment with MCP enabled (and **generative orchestration** turned on — it's
  a prerequisite for MCP tool use in agents/workflows).
- Optional: Node, for the MCP Inspector (`npx @modelcontextprotocol/inspector`).

## 2. Run and test locally

```bash
# from repo root
dotnet test                                   # 8 engine tests
dotnet run --project src/CaseTriage.McpServer  # serves http://localhost:5099 by default

# in a second shell — full MCP handshake against the running server
BASE=http://localhost:5099 ./test/smoke-tests.sh
```

`smoke-tests.sh` performs exactly what Copilot Studio does on connect:
`initialize` → `tools/list` → `tools/call`. Results stream back as SSE `data:` lines carrying
JSON-RPC, which the script unwraps.

Inspect interactively:

```bash
npx @modelcontextprotocol/inspector
# transport: Streamable HTTP   URL: http://localhost:5099/mcp
```

> Local default is `Security:Mode = None` for the Inspector/smoke tests. **Never** deploy with
> `None`.

## 3. Containerize and deploy to Azure

```bash
# Build & push the image (ACR build avoids a local Docker daemon)
az group create -n rg-casetriage -l eastus
ACR=$(az acr create -g rg-casetriage -n casetriage$RANDOM --sku Standard --query name -o tsv)
az acr build -r "$ACR" -t case-triage-mcp:1.0.0 -f deploy/Dockerfile .

# Deploy the stack (Container Apps + Log Analytics + UAMI w/ AcrPull)
LOGIN_SERVER=$(az acr show -n "$ACR" --query loginServer -o tsv)
az deployment group create -g rg-casetriage -f deploy/main.bicep \
  -p containerImage="$LOGIN_SERVER/case-triage-mcp:1.0.0" \
     securityMode=ApiKey \
     apiKey="$(openssl rand -hex 24)"

# Grab the endpoint to register in Copilot Studio
az deployment group show -g rg-casetriage -n main \
  --query properties.outputs.mcpEndpoint.value -o tsv
```

The Bicep wires a **user-assigned managed identity** with **AcrPull** (no registry admin creds),
HTTP autoscaling (1→5 replicas), `/health` liveness+readiness probes, and—when
`securityMode=ApiKey`—stores the key as a Container App **secret** referenced by
`Security__ApiKeys__0`.

> Note the env-var mapping: nested config binds with `__`, so `Security:Mode` → `Security__Mode`,
> and the first API key → `Security__ApiKeys__0`.

## 4. Register the server in Copilot Studio

**Option A — native MCP wizard (fastest).** In your agent: **Tools → Add a tool → Model Context
Protocol**, paste the `/mcp` URL, choose the auth type (API key header, or OAuth 2.0 for the Entra
path), and add. Copilot Studio creates the custom connector + connection reference under the hood
and discovers the three tools automatically.

**Option B — custom connector from the OpenAPI file (more control).** In Power Apps → **Custom
connectors → New → Import OpenAPI file**, import `deploy/connector/apiDefinition.swagger.yaml`.
Set `host:` to your Container App FQDN first. The marker that makes this an MCP server rather than a
plain REST action is:

```yaml
paths:
  /mcp:
    post:
      x-ms-agentic-protocol: mcp-streamable-1.0
```

Then in the agent: **Tools → Add a tool → Model Context Protocol →** pick your connector.

Either way, as you add/remove `[McpServerTool]` methods on the server, Copilot Studio reflects the
tool list dynamically.

## 5. Compose into an agent workflow (the June 2026 designer)

This is the payoff and the heart of the blog. In the new unified workflow designer, combine an
**agent node** (non-deterministic reasoning) with **MCP tool nodes** (deterministic execution):

```
Trigger: new/updated case
   │
   ▼
[Dataverse MCP] get_record            ← first-party server: read the raw case + account
   │  (caseId, severity, accountTier, …)
   ▼
[Agent node] enrich                   ← summarize latest customer message, derive sentiment
   │  (sentimentScore, affectedUsers)
   ▼
[Case Triage MCP] triage_case         ← YOUR deterministic policy: score, band, routing
   │  (priorityBand, routingQueue, escalationRecommended)
   ▼
[Case Triage MCP] evaluate_sla        ← YOUR SLA math: breach risk, remaining minutes
   │
   ▼
[Dynamics 365 MCP] / [Dataverse MCP]  ← write priority back, assign queue, raise escalation
   write_record / action
```

Why split it this way: the **agent node** handles the fuzzy part (reading free text, judging
sentiment); the **MCP nodes** handle the parts that must be **reproducible and auditable** (the
score, the SLA decision). The workflow passes structured outputs between steps, so each node is
independently testable and versioned. The same `case-triage-mcp` server is reused across every
agent and workflow in the tenant — no bespoke connector per system.

## 6. Authentication & identity

- **API key** (`Security:Mode = ApiKey`): one header (`x-api-key`), trivial to wire to the
  connector. Good for internal/preview. Keys compared in fixed time; sourced from a Container App
  secret / Key Vault, never source control.
- **Entra JWT** (`Security:Mode = EntraJwt`): set `Security:Authority` and `Security:Audience`; the
  MCP endpoint then requires a valid bearer token. Recommended for production. Copilot Studio's MCP
  wizard supports OAuth 2.0 including Dynamic Client Registration with discovery.
- **Entra Agent ID** (preview): give each Copilot Studio agent its own Entra identity so connector
  permissions, Conditional Access, and DLP scope to the *individual agent*. Pairs naturally with the
  Entra JWT mode above.

---

## Caveats / things to verify in your tenant (as of June 2026)

- **Preview vs GA.** "MCP-compliant tools in agent workflows" and the rebuilt orchestrator/workflow
  designer are in **public preview**. Microsoft's Message Center notes GA for MCP-in-workflows on
  **2026-07-15**, while the release planner lists **October 2026** — confirm before you rely on a
  date.
- **Generative orchestration is a prerequisite** for MCP tool use — enable it on the agent.
- **Streamable HTTP only.** SSE is deprecated and unsupported by Copilot Studio; this server uses
  Streamable HTTP by default and never enables legacy SSE.
- **Licensing.** MCP tool invocation and several first-party servers meter via **Copilot Credits**;
  Dataverse MCP tools are billed when called by agents created outside Copilot Studio. Validate
  tenant licensing before publishing any cost numbers.
- **Package versions.** Built against `ModelContextProtocol.AspNetCore` **1.4.0** (stable) and MCP
  protocol revision **2025-11-25**. Re-check latest stable before you ship.

## Verified locally

`dotnet test` → **8/8 passing**. `smoke-tests.sh` → `initialize` (protocol 2025-11-25) +
`tools/list` (3 tools) + `tools/call` for `triage_case` and `evaluate_sla` all return correct
structured results.
