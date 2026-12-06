using System.Globalization;
using System.Text.RegularExpressions;
using Honua.Console.Contracts;

namespace Honua.Console.Shell.Models;

public sealed record OpsFindingView(
    string Id,
    string Rule,
    OperateStatus Severity,
    string SeverityLabel,
    string Title,
    string Explanation,
    string DetectedAt,
    DateTimeOffset DetectedAtValue,
    IReadOnlyList<OpsFindingSubjectRow> Subject,
    IReadOnlyList<string> EvidenceRefs,
    OpsFindingActionView? RecommendedAction,
    string? OperationId = null)
{
    public bool HasAction => RecommendedAction is not null;

    public bool IsOpen => Severity.State is "critical" or "warning";

    public string RuleLabel => OpsFindingsMapper.Humanize(Rule);

    public string InvestigateHref => string.IsNullOrWhiteSpace(OperationId)
        ? $"{OperateObservabilityRoutes.Observability}#events"
        : CorrelationIdRoutes.Resolve(CorrelationIdKind.OperationId, OperationId);

    public OpsFindingAcknowledgement? Acknowledgement { get; init; }
}

public sealed record OpsFindingAcknowledgement(string AcknowledgedAt, string AcknowledgedBy);

public sealed record OpsFindingSubjectRow(string Label, string Value, string? FullValue = null);

public sealed record OpsFindingActionView(
    string Kind,
    string Summary,
    string Reason,
    bool AutoSafe,
    int BlastRadius);

public static partial class OpsFindingsMapper
{
    private static readonly char[] _identifierSeparators = ['/', ':'];

    public static IReadOnlyList<OpsFindingView> Map(OpsFindingsListResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        return (response.Findings ?? [])
            .Select(MapFinding)
            .ToArray();
    }

    private static OpsFindingView MapFinding(OpsFindingResponse finding)
    {
        var severity = SeverityStatus(finding.Severity);
        return new OpsFindingView(
            finding.Id ?? string.Empty,
            string.IsNullOrWhiteSpace(finding.Rule) ? "(unknown rule)" : finding.Rule!,
            severity,
            string.IsNullOrWhiteSpace(finding.Severity) ? severity.Label : finding.Severity!,
            string.IsNullOrWhiteSpace(finding.Title) ? "(untitled finding)" : ReadableTitle(finding.Title!),
            finding.Explanation ?? string.Empty,
            FormatTimestamp(finding.DetectedAt),
            finding.DetectedAt,
            MapSubject(finding.Subject),
            finding.EvidenceRefs ?? [],
            finding.RecommendedAction is null
                ? null
                : new OpsFindingActionView(
                    string.IsNullOrWhiteSpace(finding.RecommendedAction.Kind) ? "action" : finding.RecommendedAction.Kind!,
                    finding.RecommendedAction.Summary ?? string.Empty,
                    finding.RecommendedAction.Reason ?? string.Empty,
                    finding.RecommendedAction.AutoSafe,
                    Math.Max(1, finding.RecommendedAction.BlastRadius)),
            finding.Subject?.OperationId)
        {
            Acknowledgement = finding.AcknowledgedAt is { } acknowledgedAt
                ? new OpsFindingAcknowledgement(FormatTimestamp(acknowledgedAt), finding.AcknowledgedBy ?? "an operator")
                : null
        };
    }

    private static IReadOnlyList<OpsFindingSubjectRow> MapSubject(OpsFindingSubjectResponse? subject)
    {
        if (subject is null)
        {
            return [];
        }

        var rows = new List<OpsFindingSubjectRow>(6);
        AddTargetRow(rows, subject.TargetId);
        AddRow(rows, "Workload", subject.WorkloadId);
        AddRow(rows, "Channel", subject.Channel);
        AddRow(rows, "Operation", subject.OperationId);
        AddRow(rows, "Release", subject.ReleaseVersion);
        AddRow(rows, "Protocol", subject.Protocol);
        return rows;
    }

    public static int CountOpen(IEnumerable<OpsFindingView> findings) => findings.Count(finding => finding.IsOpen);

    public static OperateStatus WithOpenFindings(OperateStatus overall, int? openFindings) =>
        openFindings is > 0 and var count && !overall.IsBreach && !overall.IsNeutral
            ? new OperateStatus("degraded", $"{OpenFindingsText(count)} to review.")
            : overall;

    public static string OpenFindingsText(int count) => count == 1 ? "1 open finding" : $"{count} open findings";

    public static string Humanize(string identifier)
    {
        var words = identifier.Replace('-', ' ').Replace('_', ' ').Trim();
        if (words.Length == 0) return identifier;
        words = SloWord().Replace(words, "SLO");
        return char.ToUpperInvariant(words[0]) + words[1..];
    }

    public static string ShortName(string identifier)
    {
        var trimmed = identifier.TrimEnd(_identifierSeparators);
        var last = trimmed.LastIndexOfAny(_identifierSeparators);
        return last < 0 || last == trimmed.Length - 1 ? trimmed : trimmed[(last + 1)..];
    }

    private static string ReadableTitle(string title) =>
        DiagnosisToken().Replace(title, match => Humanize(match.Groups["name"].Value).ToLowerInvariant());

    private static void AddTargetRow(List<OpsFindingSubjectRow> rows, string? target)
    {
        if (string.IsNullOrWhiteSpace(target)) return;
        var shortName = ShortName(target);
        rows.Add(new OpsFindingSubjectRow("Resource", shortName, shortName == target ? null : target));
    }

    [GeneratedRegex(@"\bslo\b", RegexOptions.IgnoreCase)]
    private static partial Regex SloWord();

    [GeneratedRegex(@"\b[a-z]+:(?<name>[a-z0-9]+(?:_[a-z0-9]+)+)\b")]
    private static partial Regex DiagnosisToken();

    private static void AddRow(List<OpsFindingSubjectRow> rows, string label, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            rows.Add(new OpsFindingSubjectRow(label, value!));
        }
    }

    // Severity maps to the shared status vocabulary so the chip colors match the rest of
    // Operate: Critical -> danger, Warning -> warning, Info -> info/neutral.
    private static OperateStatus SeverityStatus(string? severity) =>
        (severity?.Trim().ToLowerInvariant()) switch
        {
            "critical" => new OperateStatus("critical", "Critical: an active operational problem requiring prompt action."),
            "warning" => new OperateStatus("warning", "Warning: a condition that may degrade service if unaddressed."),
            "info" => new OperateStatus("info", "Informational: an observation with no urgency."),
            null or "" => new OperateStatus("unknown", "Severity not reported."),
            _ => new OperateStatus("unknown", severity!)
        };

    private static string FormatTimestamp(DateTimeOffset timestamp) =>
        timestamp == default
            ? "unknown"
            : Services.ConsoleTimestampFormatter.FormatDateTimeWithSeconds(timestamp);
}
