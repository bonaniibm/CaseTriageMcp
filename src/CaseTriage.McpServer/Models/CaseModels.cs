using System.ComponentModel;

namespace CaseTriage.McpServer.Models;

/// <summary>Customer commercial tier. Drives SLA targets and priority weighting.</summary>
public enum CustomerTier
{
    Smb,
    MidMarket,
    Enterprise,
    Strategic
}

/// <summary>Case severity as classified at intake.</summary>
public enum Severity
{
    Sev4,
    Sev3,
    Sev2,
    Sev1
}

/// <summary>
/// Structured input describing a single support case to be triaged.
/// Mirrors the fields an agent can read from the Dataverse / Dynamics 365 case
/// record via the first-party MCP server, then hand to this deterministic engine.
/// </summary>
public sealed record TriageRequest
{
    [Description("Case severity classified at intake: Sev1 (highest) through Sev4 (lowest).")]
    public Severity Severity { get; init; } = Severity.Sev3;

    [Description("Commercial tier of the customer: Smb, MidMarket, Enterprise, or Strategic.")]
    public CustomerTier CustomerTier { get; init; } = CustomerTier.MidMarket;

    [Description("Annual recurring revenue at risk for this account, in USD. Used (log-scaled) to weight priority.")]
    public decimal RevenueAtRiskUsd { get; init; }

    [Description("Number of distinct users impacted by the issue.")]
    public int AffectedUsers { get; init; }

    [Description("Sentiment score of the latest customer message, from -1.0 (very negative) to 1.0 (very positive).")]
    public double SentimentScore { get; init; }

    [Description("How long the case has been open, in hours.")]
    public double OpenDurationHours { get; init; }

    [Description("Whether the customer has an active executive escalation or named-account flag.")]
    public bool ExecutiveEscalation { get; init; }
}

/// <summary>One contributing factor in a priority score, for full explainability/audit.</summary>
public sealed record ScoreFactor(
    [property: Description("Name of the contributing factor.")] string Factor,
    [property: Description("Points this factor added to the raw score.")] double Points,
    [property: Description("Human-readable reason for the points awarded.")] string Detail);

/// <summary>Deterministic, explainable triage result.</summary>
public sealed record TriageResult
{
    [Description("Final normalized priority score from 0 (lowest) to 100 (highest).")]
    public int PriorityScore { get; init; }

    [Description("Priority band derived from the score: P1 (critical) through P4 (low).")]
    public string PriorityBand { get; init; } = "P4";

    [Description("Recommended routing queue for this case.")]
    public string RoutingQueue { get; init; } = string.Empty;

    [Description("Whether this case should trigger an automated escalation per policy.")]
    public bool EscalationRecommended { get; init; }

    [Description("Per-factor breakdown of how the score was computed, for audit and transparency.")]
    public IReadOnlyList<ScoreFactor> Factors { get; init; } = [];

    [Description("Short natural-language rationale an agent can relay to a human.")]
    public string Rationale { get; init; } = string.Empty;

    [Description("Version of the triage policy used, so results are reproducible and auditable.")]
    public string PolicyVersion { get; init; } = string.Empty;
}
