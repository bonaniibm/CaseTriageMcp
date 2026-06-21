using System.ComponentModel;
using CaseTriage.McpServer.Models;
using CaseTriage.McpServer.Services;
using ModelContextProtocol.Server;

namespace CaseTriage.McpServer.Tools;

/// <summary>
/// MCP tools for deterministic case triage. Each [McpServerTool] method becomes a tool
/// that Copilot Studio discovers automatically (name, description, inputs, outputs are
/// inherited from this signature and the [Description] attributes on the model types).
/// </summary>
[McpServerToolType]
public sealed class CaseTriageTools
{
    private readonly ICasePriorityEngine _engine;

    // Instance tool types are constructed per-invocation from DI, so constructor
    // injection of registered services works as expected.
    public CaseTriageTools(ICasePriorityEngine engine) => _engine = engine;

    [McpServerTool(Name = "triage_case")]
    [Description(
        "Compute a deterministic, explainable priority score (0-100), priority band (P1-P4), " +
        "and recommended routing queue for a support case. Returns a per-factor breakdown so the " +
        "decision is fully auditable. Use this after reading the case record from Dataverse/Dynamics.")]
    public TriageResult TriageCase(
        [Description("Structured case attributes to triage.")] TriageRequest request)
        => _engine.Triage(request);

    [McpServerTool(Name = "describe_triage_policy")]
    [Description(
        "Return the active triage scoring policy: factor weights, band thresholds, and policy version. " +
        "Use this to explain to a human HOW priority scores are calculated.")]
    public object DescribeTriagePolicy()
    {
        var p = _engine.Policy;
        return new
        {
            p.Version,
            SeverityPoints = p.SeverityPoints,
            TierPoints = p.TierPoints,
            Caps = new
            {
                Revenue = p.MaxRevenuePoints,
                AffectedUsers = p.MaxAffectedUserPoints,
                Sentiment = p.MaxSentimentPoints,
                Aging = p.MaxAgingPoints,
                ExecutiveEscalation = p.ExecutiveEscalationPoints
            },
            BandThresholds = new { P1 = p.P1Threshold, P2 = p.P2Threshold, P3 = p.P3Threshold }
        };
    }
}
