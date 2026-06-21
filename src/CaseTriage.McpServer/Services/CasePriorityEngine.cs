using CaseTriage.McpServer.Configuration;
using CaseTriage.McpServer.Models;
using Microsoft.Extensions.Options;

namespace CaseTriage.McpServer.Services;

public interface ICasePriorityEngine
{
    TriageResult Triage(TriageRequest request);
    TriagePolicyOptions Policy { get; }
}

/// <summary>
/// Deterministic, fully explainable case-prioritization engine. This is the proprietary
/// business logic that the first-party Dataverse / Dynamics 365 MCP servers do NOT provide:
/// they return the raw case record; this engine turns it into a governed decision.
/// Pure and side-effect free, so it is trivially unit-testable and horizontally scalable.
/// </summary>
public sealed class CasePriorityEngine : ICasePriorityEngine
{
    private readonly TriagePolicyOptions _policy;

    public CasePriorityEngine(IOptions<TriagePolicyOptions> policy) => _policy = policy.Value;

    public TriagePolicyOptions Policy => _policy;

    public TriageResult Triage(TriageRequest r)
    {
        var factors = new List<ScoreFactor>();
        double score = 0;

        // 1. Severity.
        double sev = _policy.SeverityPoints.GetValueOrDefault(r.Severity, 6);
        score += sev;
        factors.Add(new ScoreFactor("Severity", Round(sev), $"{r.Severity} contributes {Round(sev)} pts."));

        // 2. Customer tier.
        double tier = _policy.TierPoints.GetValueOrDefault(r.CustomerTier, 4);
        score += tier;
        factors.Add(new ScoreFactor("CustomerTier", Round(tier), $"{r.CustomerTier} contributes {Round(tier)} pts."));

        // 3. Revenue at risk (log-scaled so a $5M account doesn't dwarf everything linearly).
        double rev = LogScaled((double)r.RevenueAtRiskUsd, anchor: 1_000_000, max: _policy.MaxRevenuePoints);
        score += rev;
        factors.Add(new ScoreFactor("RevenueAtRisk", Round(rev),
            $"${r.RevenueAtRiskUsd:N0} ARR at risk contributes {Round(rev)} pts (log-scaled)."));

        // 4. Affected users (log-scaled).
        double users = LogScaled(r.AffectedUsers, anchor: 500, max: _policy.MaxAffectedUserPoints);
        score += users;
        factors.Add(new ScoreFactor("AffectedUsers", Round(users),
            $"{r.AffectedUsers} users affected contributes {Round(users)} pts (log-scaled)."));

        // 5. Sentiment: -1 (very negative) -> full points; +1 (very positive) -> 0.
        double clampedSentiment = Math.Clamp(r.SentimentScore, -1.0, 1.0);
        double sentiment = (1.0 - (clampedSentiment + 1.0) / 2.0) * _policy.MaxSentimentPoints;
        score += sentiment;
        factors.Add(new ScoreFactor("Sentiment", Round(sentiment),
            $"Sentiment {clampedSentiment:0.00} contributes {Round(sentiment)} pts (more negative = higher)."));

        // 6. Aging: linearly ramps to max over 72h open.
        double aging = Math.Min(r.OpenDurationHours / 72.0, 1.0) * _policy.MaxAgingPoints;
        score += aging;
        factors.Add(new ScoreFactor("Aging", Round(aging),
            $"Open {r.OpenDurationHours:0.0}h contributes {Round(aging)} pts."));

        // 7. Executive escalation flag.
        if (r.ExecutiveEscalation)
        {
            score += _policy.ExecutiveEscalationPoints;
            factors.Add(new ScoreFactor("ExecutiveEscalation", Round(_policy.ExecutiveEscalationPoints),
                "Executive/named-account escalation flag set."));
        }

        int finalScore = (int)Math.Round(Math.Clamp(score, 0, 100), MidpointRounding.AwayFromZero);
        string band = Band(finalScore);
        string queue = Route(band, r);
        bool escalate = band is "P1" || r.ExecutiveEscalation;

        return new TriageResult
        {
            PriorityScore = finalScore,
            PriorityBand = band,
            RoutingQueue = queue,
            EscalationRecommended = escalate,
            Factors = factors,
            PolicyVersion = _policy.Version,
            Rationale = $"Scored {finalScore}/100 -> {band}. Routed to '{queue}'." +
                        (escalate ? " Escalation recommended." : string.Empty)
        };
    }

    private string Band(int score) =>
        score >= _policy.P1Threshold ? "P1" :
        score >= _policy.P2Threshold ? "P2" :
        score >= _policy.P3Threshold ? "P3" : "P4";

    private static string Route(string band, TriageRequest r)
    {
        if (band == "P1") return "critical-incident-bridge";
        if (r.CustomerTier is CustomerTier.Strategic) return "named-account-team";
        return band switch
        {
            "P2" => "tier2-priority-queue",
            "P3" => "tier1-standard-queue",
            _ => "self-service-deflection"
        };
    }

    /// <summary>Logarithmic scaling: 0 -> 0, value==anchor -> ~max, saturating gently beyond.</summary>
    private static double LogScaled(double value, double anchor, double max)
    {
        if (value <= 0) return 0;
        double ratio = Math.Log10(1 + value) / Math.Log10(1 + anchor);
        return Math.Min(ratio, 1.0) * max;
    }

    private static double Round(double v) => Math.Round(v, 1, MidpointRounding.AwayFromZero);
}
