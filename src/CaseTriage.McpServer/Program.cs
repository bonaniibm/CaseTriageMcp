using CaseTriage.McpServer.Configuration;
using CaseTriage.McpServer.Security;
using CaseTriage.McpServer.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;

const string McpPath = "/mcp";

var builder = WebApplication.CreateBuilder(args);

// ---- Options ------------------------------------------------------------
builder.Services.Configure<SecurityOptions>(builder.Configuration.GetSection(SecurityOptions.SectionName));
builder.Services.Configure<TriagePolicyOptions>(builder.Configuration.GetSection(TriagePolicyOptions.SectionName));
builder.Services.Configure<SlaPolicyOptions>(builder.Configuration.GetSection(SlaPolicyOptions.SectionName));
builder.Services.Configure<BusinessCalendarOptions>(builder.Configuration.GetSection(BusinessCalendarOptions.SectionName));

var security = builder.Configuration.GetSection(SecurityOptions.SectionName).Get<SecurityOptions>() ?? new SecurityOptions();

// ---- Domain services ----------------------------------------------------
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<BusinessCalendar>();
builder.Services.AddSingleton<ICasePriorityEngine, CasePriorityEngine>();
builder.Services.AddSingleton<ISlaCalculator, SlaCalculator>();

// ---- MCP server (Streamable HTTP) --------------------------------------
// Stateless mode: any replica can serve any request, so the server scales horizontally
// behind Azure Container Apps / a load balancer without session affinity. This disables
// server-to-client features (sampling/elicitation), which these tools don't need.
builder.Services
    .AddMcpServer(options =>
    {
        options.ServerInfo = new() { Name = "case-triage-mcp", Version = "1.0.0" };
    })
    .WithHttpTransport(http => http.Stateless = true)
    .WithToolsFromAssembly();

// ---- Auth ---------------------------------------------------------------
if (security.Mode == SecurityMode.EntraJwt)
{
    builder.Services
        .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
        .AddJwtBearer(options =>
        {
            options.Authority = security.Authority;
            options.Audience = security.Audience;
            options.TokenValidationParameters.ValidateIssuer = true;
            options.TokenValidationParameters.ValidateAudience = true;
        });
    builder.Services.AddAuthorization();
}

// ---- CORS (Copilot Studio / Power Platform makes cross-origin calls) -----
builder.Services.AddCors(o => o.AddDefaultPolicy(p =>
    p.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod()));

var app = builder.Build();

app.UseCors();

// Health probe for Container Apps. MCP JSON-RPC responses aren't valid health checks,
// so expose a dedicated endpoint.
app.MapGet("/health", () => Results.Ok(new { status = "healthy", service = "case-triage-mcp" }));

// API-key gate (no-op unless Security:Mode == ApiKey).
app.UseMiddleware<ApiKeyMiddleware>(McpPath);

var mcp = app.MapMcp(McpPath);

// Entra JWT gate (only when configured).
if (security.Mode == SecurityMode.EntraJwt)
{
    app.UseAuthentication();
    app.UseAuthorization();
    mcp.RequireAuthorization();
}

app.Logger.LogInformation("case-triage-mcp starting. Security mode: {Mode}. MCP endpoint: {Path}",
    security.Mode, McpPath);

app.Run();
