using System.ComponentModel;
using CaseTriage.McpServer.Models;

namespace CaseTriage.McpServer.Models;

/// <summary>Structured input for evaluating SLA status on an open case.</summary>
public sealed record SlaRequest
{
    [Description("Commercial tier of the customer, which selects the SLA target set.")]
    public CustomerTier CustomerTier { get; init; } = CustomerTier.MidMarket;

    [Description("Case severity, which selects the SLA target within the tier.")]
    public Severity Severity { get; init; } = Severity.Sev3;

    [Description("UTC timestamp when the case was created, in ISO 8601 (e.g. 2026-06-21T09:30:00Z).")]
    public DateTimeOffset CreatedUtc { get; init; }

    [Description("UTC timestamp of the first agent response, if one has occurred. Null if not yet responded.")]
    public DateTimeOffset? FirstRespondedUtc { get; init; }

    [Description("UTC timestamp to evaluate against. Defaults to the server's current UTC time when omitted.")]
    public DateTimeOffset? AsOfUtc { get; init; }

    [Description("If true, elapsed time counts only business hours (Mon-Fri, configured window). If false, 24x7.")]
    public bool BusinessHoursOnly { get; init; } = true;
}

/// <summary>Per-clock SLA status (e.g. first response, resolution).</summary>
public sealed record SlaClock(
    [property: Description("Which SLA clock this represents, e.g. 'FirstResponse' or 'Resolution'.")] string Clock,
    [property: Description("Target duration for this clock, in minutes.")] int TargetMinutes,
    [property: Description("Elapsed time consumed against the target, in minutes.")] int ElapsedMinutes,
    [property: Description("Remaining time before breach, in minutes. Negative means already breached.")] int RemainingMinutes,
    [property: Description("Fraction of the target consumed, 0.0 to 1.0+ (over 1.0 means breached).")] double ConsumedFraction,
    [property: Description("Status: OnTrack, AtRisk, or Breached.")] string Status);

/// <summary>Deterministic SLA evaluation result.</summary>
public sealed record SlaResult
{
    [Description("Status of each relevant SLA clock for this case.")]
    public IReadOnlyList<SlaClock> Clocks { get; init; } = [];

    [Description("Overall worst-case status across all clocks: OnTrack, AtRisk, or Breached.")]
    public string OverallStatus { get; init; } = "OnTrack";

    [Description("Whether escalation is recommended because a clock is breached or at risk.")]
    public bool EscalationRecommended { get; init; }

    [Description("Short natural-language summary an agent can relay to a human.")]
    public string Summary { get; init; } = string.Empty;

    [Description("Version of the SLA policy used, for reproducibility and audit.")]
    public string PolicyVersion { get; init; } = string.Empty;
}
