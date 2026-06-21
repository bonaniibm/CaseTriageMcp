using System.ComponentModel;
using CaseTriage.McpServer.Models;
using CaseTriage.McpServer.Services;
using ModelContextProtocol.Server;

namespace CaseTriage.McpServer.Tools;

/// <summary>MCP tools for deterministic SLA evaluation.</summary>
[McpServerToolType]
public sealed class SlaTools
{
    private readonly ISlaCalculator _calculator;

    public SlaTools(ISlaCalculator calculator) => _calculator = calculator;

    [McpServerTool(Name = "evaluate_sla")]
    [Description(
        "Evaluate SLA status for an open case against tier/severity targets. Returns first-response " +
        "and resolution clocks with elapsed/remaining minutes, consumed fraction, and OnTrack/AtRisk/" +
        "Breached status, plus an escalation recommendation. Supports 24x7 or business-hours timing.")]
    public SlaResult EvaluateSla(
        [Description("Structured SLA evaluation request.")] SlaRequest request)
        => _calculator.Evaluate(request);
}
