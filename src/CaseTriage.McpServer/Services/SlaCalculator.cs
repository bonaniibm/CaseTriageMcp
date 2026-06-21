using CaseTriage.McpServer.Configuration;
using CaseTriage.McpServer.Models;
using Microsoft.Extensions.Options;

namespace CaseTriage.McpServer.Services;

public interface ISlaCalculator
{
    SlaResult Evaluate(SlaRequest request);
    SlaPolicyOptions Policy { get; }
}

public sealed class SlaCalculator : ISlaCalculator
{
    private readonly SlaPolicyOptions _policy;
    private readonly BusinessCalendar _calendar;
    private readonly TimeProvider _clock;
    private readonly Dictionary<(CustomerTier, Severity), SlaTarget> _targets;

    public SlaCalculator(IOptions<SlaPolicyOptions> policy, BusinessCalendar calendar, TimeProvider clock)
    {
        _policy = policy.Value;
        _calendar = calendar;
        _clock = clock;
        _targets = _policy.Targets.ToDictionary(
            e => (e.Tier, e.Severity),
            e => new SlaTarget { FirstResponseMinutes = e.FirstResponseMinutes, ResolutionMinutes = e.ResolutionMinutes });
    }

    public SlaPolicyOptions Policy => _policy;

    public SlaResult Evaluate(SlaRequest r)
    {
        DateTimeOffset asOf = r.AsOfUtc ?? _clock.GetUtcNow();
        SlaTarget target = ResolveTarget(r.CustomerTier, r.Severity);

        var clocks = new List<SlaClock>();

        // First-response clock: stops once first response has occurred.
        DateTimeOffset frEnd = r.FirstRespondedUtc ?? asOf;
        int frElapsed = _calendar.ElapsedMinutes(r.CreatedUtc, frEnd, r.BusinessHoursOnly);
        clocks.Add(BuildClock("FirstResponse", target.FirstResponseMinutes, frElapsed,
            stopped: r.FirstRespondedUtc.HasValue));

        // Resolution clock: runs until now (we don't have a resolved timestamp in this request shape).
        int resElapsed = _calendar.ElapsedMinutes(r.CreatedUtc, asOf, r.BusinessHoursOnly);
        clocks.Add(BuildClock("Resolution", target.ResolutionMinutes, resElapsed, stopped: false));

        string overall = WorstStatus(clocks);
        bool escalate = overall is "Breached" or "AtRisk";

        return new SlaResult
        {
            Clocks = clocks,
            OverallStatus = overall,
            EscalationRecommended = escalate,
            PolicyVersion = _policy.Version,
            Summary = BuildSummary(r, clocks, overall)
        };
    }

    private SlaClock BuildClock(string name, int targetMinutes, int elapsedMinutes, bool stopped)
    {
        int remaining = targetMinutes - elapsedMinutes;
        double consumed = targetMinutes <= 0 ? 0 : (double)elapsedMinutes / targetMinutes;

        string status =
            stopped && consumed <= 1.0 ? "OnTrack" :
            consumed >= 1.0 ? "Breached" :
            consumed >= _policy.AtRiskThreshold ? "AtRisk" : "OnTrack";

        return new SlaClock(name, targetMinutes, elapsedMinutes, remaining,
            Math.Round(consumed, 3), status);
    }

    private SlaTarget ResolveTarget(CustomerTier tier, Severity sev)
        => _targets.TryGetValue((tier, sev), out var t) ? t : DefaultTarget(tier, sev);

    /// <summary>Sensible built-in defaults so the server is useful before any config is supplied.</summary>
    private static SlaTarget DefaultTarget(CustomerTier tier, Severity sev)
    {
        int fr = sev switch { Severity.Sev1 => 15, Severity.Sev2 => 60, Severity.Sev3 => 240, _ => 480 };
        int res = sev switch { Severity.Sev1 => 240, Severity.Sev2 => 480, Severity.Sev3 => 1440, _ => 2880 };
        double tierFactor = tier switch
        {
            CustomerTier.Strategic => 0.5, CustomerTier.Enterprise => 0.7,
            CustomerTier.MidMarket => 1.0, _ => 1.3
        };
        return new SlaTarget
        {
            FirstResponseMinutes = (int)(fr * tierFactor),
            ResolutionMinutes = (int)(res * tierFactor)
        };
    }

    private static string WorstStatus(IEnumerable<SlaClock> clocks)
    {
        var statuses = clocks.Select(c => c.Status).ToHashSet();
        if (statuses.Contains("Breached")) return "Breached";
        if (statuses.Contains("AtRisk")) return "AtRisk";
        return "OnTrack";
    }

    private static string BuildSummary(SlaRequest r, IReadOnlyList<SlaClock> clocks, string overall)
    {
        var fr = clocks.First(c => c.Clock == "FirstResponse");
        var res = clocks.First(c => c.Clock == "Resolution");
        string mode = r.BusinessHoursOnly ? "business-hours" : "24x7";
        return $"{r.CustomerTier}/{r.Severity} ({mode}): overall {overall}. " +
               $"First response {fr.Status} ({fr.RemainingMinutes} min remaining), " +
               $"resolution {res.Status} ({res.RemainingMinutes} min remaining).";
    }
}
