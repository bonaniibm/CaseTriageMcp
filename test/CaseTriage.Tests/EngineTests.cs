using CaseTriage.McpServer.Configuration;
using CaseTriage.McpServer.Models;
using CaseTriage.McpServer.Services;
using Microsoft.Extensions.Options;
using Xunit;

namespace CaseTriage.Tests;

public class TriageEngineTests
{
    private static CasePriorityEngine NewEngine() =>
        new(Options.Create(new TriagePolicyOptions()));

    [Fact]
    public void StrategicSev1WorstCase_IsP1_AndEscalates()
    {
        var result = NewEngine().Triage(new TriageRequest
        {
            Severity = Severity.Sev1,
            CustomerTier = CustomerTier.Strategic,
            RevenueAtRiskUsd = 2_000_000m,
            AffectedUsers = 1200,
            SentimentScore = -0.8,
            OpenDurationHours = 30,
            ExecutiveEscalation = true
        });

        Assert.Equal(100, result.PriorityScore);
        Assert.Equal("P1", result.PriorityBand);
        Assert.Equal("critical-incident-bridge", result.RoutingQueue);
        Assert.True(result.EscalationRecommended);
    }

    [Fact]
    public void SmbSev4LowTouch_IsP4_AndDoesNotEscalate()
    {
        var result = NewEngine().Triage(new TriageRequest
        {
            Severity = Severity.Sev4,
            CustomerTier = CustomerTier.Smb,
            RevenueAtRiskUsd = 5_000m,
            AffectedUsers = 1,
            SentimentScore = 0.6,
            OpenDurationHours = 1,
            ExecutiveEscalation = false
        });

        Assert.Equal("P4", result.PriorityBand);
        Assert.False(result.EscalationRecommended);
    }

    [Fact]
    public void Score_IsBounded_0_To_100()
    {
        var engine = NewEngine();
        var maxed = engine.Triage(new TriageRequest
        {
            Severity = Severity.Sev1, CustomerTier = CustomerTier.Strategic,
            RevenueAtRiskUsd = decimal.MaxValue / 2, AffectedUsers = int.MaxValue,
            SentimentScore = -1, OpenDurationHours = 10_000, ExecutiveEscalation = true
        });
        var minned = engine.Triage(new TriageRequest
        {
            Severity = Severity.Sev4, CustomerTier = CustomerTier.Smb,
            RevenueAtRiskUsd = 0, AffectedUsers = 0, SentimentScore = 1,
            OpenDurationHours = 0, ExecutiveEscalation = false
        });

        Assert.InRange(maxed.PriorityScore, 0, 100);
        Assert.InRange(minned.PriorityScore, 0, 100);
    }

    [Fact]
    public void RaisingSeverity_NeverLowersScore()
    {
        var engine = NewEngine();
        TriageRequest Base(Severity s) => new()
        {
            Severity = s, CustomerTier = CustomerTier.Enterprise,
            RevenueAtRiskUsd = 100_000, AffectedUsers = 20, SentimentScore = 0,
            OpenDurationHours = 5, ExecutiveEscalation = false
        };

        Assert.True(engine.Triage(Base(Severity.Sev1)).PriorityScore
                    >= engine.Triage(Base(Severity.Sev3)).PriorityScore);
    }

    [Fact]
    public void EveryResult_CarriesPolicyVersion_ForAudit()
    {
        var result = NewEngine().Triage(new TriageRequest());
        Assert.False(string.IsNullOrWhiteSpace(result.PolicyVersion));
        Assert.NotEmpty(result.Factors);
    }
}

public class SlaCalculatorTests
{
    private static SlaCalculator NewCalculator(DateTimeOffset now)
    {
        var policy = new SlaPolicyOptions
        {
            Targets =
            {
                new SlaTargetEntry { Tier = CustomerTier.Enterprise, Severity = Severity.Sev1, FirstResponseMinutes = 15, ResolutionMinutes = 240 }
            }
        };
        var calendar = new BusinessCalendar(Options.Create(new BusinessCalendarOptions()));
        var clock = new FakeTimeProvider(now);
        return new SlaCalculator(Options.Create(policy), calendar, clock);
    }

    [Fact]
    public void ConfiguredTarget_IsUsed_NotDefault()
    {
        var now = new DateTimeOffset(2026, 6, 21, 12, 0, 0, TimeSpan.Zero);
        var calc = NewCalculator(now);

        var result = calc.Evaluate(new SlaRequest
        {
            CustomerTier = CustomerTier.Enterprise,
            Severity = Severity.Sev1,
            CreatedUtc = now.AddMinutes(-100),
            BusinessHoursOnly = false
        });

        var resolution = result.Clocks.Single(c => c.Clock == "Resolution");
        Assert.Equal(240, resolution.TargetMinutes);   // configured, not the 168 default
        Assert.Equal(140, resolution.RemainingMinutes);
        Assert.Equal("OnTrack", resolution.Status);
    }

    [Fact]
    public void FirstResponseBreach_DrivesOverallBreached_AndEscalation()
    {
        var now = new DateTimeOffset(2026, 6, 21, 12, 0, 0, TimeSpan.Zero);
        var result = NewCalculator(now).Evaluate(new SlaRequest
        {
            CustomerTier = CustomerTier.Enterprise,
            Severity = Severity.Sev1,
            CreatedUtc = now.AddMinutes(-100),
            BusinessHoursOnly = false
        });

        Assert.Equal("Breached", result.OverallStatus);
        Assert.True(result.EscalationRecommended);
    }

    [Fact]
    public void BusinessHours_ExcludeNightsAndWeekends()
    {
        // Created Friday 16:00 UTC, evaluated Monday 10:00 UTC.
        // Business window 09:00-17:00 Mon-Fri => Fri 16:00-17:00 (60) + Mon 09:00-10:00 (60) = 120 min.
        var created = new DateTimeOffset(2026, 6, 19, 16, 0, 0, TimeSpan.Zero); // Friday
        var now = new DateTimeOffset(2026, 6, 22, 10, 0, 0, TimeSpan.Zero);     // Monday
        var calc = NewCalculator(now);

        var result = calc.Evaluate(new SlaRequest
        {
            CustomerTier = CustomerTier.Enterprise,
            Severity = Severity.Sev1,
            CreatedUtc = created,
            BusinessHoursOnly = true
        });

        var resolution = result.Clocks.Single(c => c.Clock == "Resolution");
        Assert.Equal(120, resolution.ElapsedMinutes);
    }
}

/// <summary>Minimal deterministic TimeProvider for tests.</summary>
internal sealed class FakeTimeProvider(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}
