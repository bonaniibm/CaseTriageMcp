using CaseTriage.McpServer.Models;

namespace CaseTriage.McpServer.Configuration;

/// <summary>Authentication posture for the MCP endpoint.</summary>
public enum SecurityMode
{
    /// <summary>No auth. Use only for local dev / MCP Inspector. Never in a shared or deployed environment.</summary>
    None,
    /// <summary>Static API key(s) presented via the configured header. Simple to wire to a Copilot Studio custom connector.</summary>
    ApiKey,
    /// <summary>OAuth 2.0 / JWT bearer validated against Microsoft Entra ID. Recommended for production.</summary>
    EntraJwt
}

public sealed class SecurityOptions
{
    public const string SectionName = "Security";

    public SecurityMode Mode { get; set; } = SecurityMode.None;

    /// <summary>Header carrying the API key when <see cref="Mode"/> is <see cref="SecurityMode.ApiKey"/>.</summary>
    public string ApiKeyHeader { get; set; } = "x-api-key";

    /// <summary>Accepted API keys. Source these from Key Vault / app settings, never source control.</summary>
    public string[] ApiKeys { get; set; } = [];

    /// <summary>Entra ID authority, e.g. https://login.microsoftonline.com/{tenantId}/v2.0.</summary>
    public string? Authority { get; set; }

    /// <summary>Expected audience (this API's Application ID URI or client id).</summary>
    public string? Audience { get; set; }
}

/// <summary>Business-hours window used when SLA clocks are computed in business time.</summary>
public sealed class BusinessCalendarOptions
{
    public const string SectionName = "BusinessCalendar";

    /// <summary>Start of the business day, 24h local-to-UTC offset assumed handled by callers. Default 09:00.</summary>
    public TimeOnly DayStart { get; set; } = new(9, 0);

    /// <summary>End of the business day. Default 17:00.</summary>
    public TimeOnly DayEnd { get; set; } = new(17, 0);

    /// <summary>Days counted as business days. Default Mon-Fri.</summary>
    public DayOfWeek[] BusinessDays { get; set; } =
    [
        DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday,
        DayOfWeek.Thursday, DayOfWeek.Friday
    ];
}

/// <summary>SLA targets for a single (tier, severity) combination.</summary>
public sealed class SlaTarget
{
    public int FirstResponseMinutes { get; set; }
    public int ResolutionMinutes { get; set; }
}

/// <summary>A single SLA target entry, bindable from a config array.</summary>
public sealed class SlaTargetEntry
{
    public CustomerTier Tier { get; set; }
    public Severity Severity { get; set; }
    public int FirstResponseMinutes { get; set; }
    public int ResolutionMinutes { get; set; }
}

/// <summary>
/// The full SLA policy. Targets are bound as a LIST (not a dictionary) on purpose:
/// .NET configuration uses ':' as a key delimiter, so a dictionary keyed "Tier:Severity"
/// would never bind from appsettings/Key Vault. A list of typed entries binds cleanly.
/// </summary>
public sealed class SlaPolicyOptions
{
    public const string SectionName = "SlaPolicy";

    public string Version { get; set; } = "sla-2026.06";

    /// <summary>Consumed fraction at/above which a clock is flagged AtRisk (before breach at 1.0).</summary>
    public double AtRiskThreshold { get; set; } = 0.8;

    /// <summary>Explicit (tier, severity) targets. Missing combinations fall back to a built-in default.</summary>
    public List<SlaTargetEntry> Targets { get; set; } = new();
}

/// <summary>Tunable weights for the triage scoring engine.</summary>
public sealed class TriagePolicyOptions
{
    public const string SectionName = "TriagePolicy";

    public string Version { get; set; } = "triage-2026.06";

    public Dictionary<Severity, double> SeverityPoints { get; set; } = new()
    {
        [Severity.Sev1] = 40, [Severity.Sev2] = 28, [Severity.Sev3] = 15, [Severity.Sev4] = 6
    };

    public Dictionary<CustomerTier, double> TierPoints { get; set; } = new()
    {
        [CustomerTier.Strategic] = 25, [CustomerTier.Enterprise] = 18,
        [CustomerTier.MidMarket] = 10, [CustomerTier.Smb] = 4
    };

    public double MaxRevenuePoints { get; set; } = 15;
    public double MaxAffectedUserPoints { get; set; } = 10;
    public double MaxSentimentPoints { get; set; } = 10;
    public double MaxAgingPoints { get; set; } = 10;
    public double ExecutiveEscalationPoints { get; set; } = 12;

    public int P1Threshold { get; set; } = 75;
    public int P2Threshold { get; set; } = 50;
    public int P3Threshold { get; set; } = 30;
}
