using CaseTriage.McpServer.Configuration;
using Microsoft.Extensions.Options;

namespace CaseTriage.McpServer.Security;

/// <summary>
/// Minimal API-key gate for the MCP endpoint. Active only when Security:Mode == ApiKey.
/// Keys are compared with a fixed-time comparison to avoid timing oracles. This is the
/// simplest auth to wire into a Copilot Studio custom connector (a single header).
/// For production prefer Security:Mode == EntraJwt.
/// </summary>
public sealed class ApiKeyMiddleware
{
    private readonly RequestDelegate _next;
    private readonly SecurityOptions _opts;
    private readonly string _protectedPath;

    public ApiKeyMiddleware(RequestDelegate next, IOptions<SecurityOptions> opts, string protectedPath)
    {
        _next = next;
        _opts = opts.Value;
        _protectedPath = protectedPath;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        if (_opts.Mode != SecurityMode.ApiKey ||
            !context.Request.Path.StartsWithSegments(_protectedPath))
        {
            await _next(context);
            return;
        }

        if (!context.Request.Headers.TryGetValue(_opts.ApiKeyHeader, out var provided) ||
            !IsValid(provided.ToString()))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await context.Response.WriteAsJsonAsync(new
            {
                jsonrpc = "2.0",
                error = new { code = -32001, message = "Unauthorized: missing or invalid API key." },
                id = (object?)null
            });
            return;
        }

        await _next(context);
    }

    private bool IsValid(string provided)
    {
        foreach (var key in _opts.ApiKeys)
        {
            if (FixedTimeEquals(provided, key)) return true;
        }
        return false;
    }

    private static bool FixedTimeEquals(string a, string b)
    {
        // Length is allowed to leak; contents are compared in fixed time.
        if (a.Length != b.Length) return false;
        int diff = 0;
        for (int i = 0; i < a.Length; i++) diff |= a[i] ^ b[i];
        return diff == 0;
    }
}
