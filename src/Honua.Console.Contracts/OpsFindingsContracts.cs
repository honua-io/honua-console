using System.Text.Json.Serialization;

namespace Honua.Console.Contracts;

// The server returns a bare payload, omits null properties, and answers 404 when a propose target is gone or has no action.
public static class OpsFindingsRoutes
{
    [OpsParityRoute("GET")]
    public const string List = "api/v1/admin/observability/findings";

    [OpsParityRoute("POST")]
    public const string ProposeTemplate = List + "/{findingId}/propose";

    [OpsParityRoute("POST")]
    public const string AcknowledgeTemplate = List + "/{findingId}/acknowledge";

    public static string Propose(string findingId) => ForFinding(ProposeTemplate, findingId);

    public static string Acknowledge(string findingId) => ForFinding(AcknowledgeTemplate, findingId);

    private static string ForFinding(string template, string findingId) =>
        template.Replace("{findingId}", Uri.EscapeDataString(findingId), StringComparison.Ordinal);
}

public sealed class OpsFindingsEvidencePosture
{
    [JsonPropertyName("sources")]
    public List<OpsFindingsEvidenceSource>? Sources { get; set; }
}

public sealed class OpsFindingsEvidenceSource
{
    [JsonPropertyName("sourceId")]
    public string? SourceId { get; set; }

    [JsonPropertyName("completeness")]
    public string? Completeness { get; set; }
}

public sealed class OpsFindingsListResponse
{
    public const string WorkflowOperationsSourceId = "honua_ops_findings.workflow_operations";

    [JsonPropertyName("evidencePosture")]
    public OpsFindingsEvidencePosture? EvidencePosture { get; set; }

    [JsonIgnore]
    public bool AreWorkflowOperationsComplete =>
        EvidencePosture?.Sources?.Any(source => source is { SourceId: WorkflowOperationsSourceId, Completeness: "complete" }) == true;

    [JsonIgnore]
    public IReadOnlyList<string> IncompleteSourceIds =>
        EvidencePosture?.Sources?
            .Where(source => source is not null
                && !string.IsNullOrWhiteSpace(source.SourceId)
                && !string.Equals(source.Completeness, "complete", StringComparison.OrdinalIgnoreCase))
            .Select(source => source.SourceId!)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToArray()
        ?? [];

    [JsonPropertyName("generatedAt")]
    public DateTimeOffset GeneratedAt { get; set; }

    [JsonPropertyName("findings")]
    public List<OpsFindingResponse>? Findings { get; set; }
}

public sealed class OpsFindingResponse
{
    [JsonPropertyName("id")]
    public string? Id { get; set; }

    [JsonPropertyName("rule")]
    public string? Rule { get; set; }

    [JsonPropertyName("severity")]
    public string? Severity { get; set; }

    [JsonPropertyName("title")]
    public string? Title { get; set; }

    [JsonPropertyName("explanation")]
    public string? Explanation { get; set; }

    [JsonPropertyName("detectedAt")]
    public DateTimeOffset DetectedAt { get; set; }

    [JsonPropertyName("acknowledgedAt")]
    public DateTimeOffset? AcknowledgedAt { get; set; }

    [JsonPropertyName("acknowledgedBy")]
    public string? AcknowledgedBy { get; set; }

    [JsonPropertyName("subject")]
    public OpsFindingSubjectResponse? Subject { get; set; }

    [JsonPropertyName("evidenceRefs")]
    public List<string>? EvidenceRefs { get; set; }

    // Null when the finding is informational and has nothing to propose.
    [JsonPropertyName("recommendedAction")]
    public OpsFindingActionResponse? RecommendedAction { get; set; }
}

public sealed class OpsFindingSubjectResponse
{
    [JsonPropertyName("targetId")]
    public string? TargetId { get; set; }

    [JsonPropertyName("workloadId")]
    public string? WorkloadId { get; set; }

    [JsonPropertyName("channel")]
    public string? Channel { get; set; }

    [JsonPropertyName("operationId")]
    public string? OperationId { get; set; }

    [JsonPropertyName("releaseVersion")]
    public string? ReleaseVersion { get; set; }

    [JsonPropertyName("protocol")]
    public string? Protocol { get; set; }
}

public sealed class OpsFindingActionResponse
{
    [JsonPropertyName("kind")]
    public string? Kind { get; set; }

    [JsonPropertyName("summary")]
    public string? Summary { get; set; }

    [JsonPropertyName("reason")]
    public string? Reason { get; set; }

    [JsonPropertyName("autoSafe")]
    public bool AutoSafe { get; set; }

    [JsonPropertyName("blastRadius")]
    public int BlastRadius { get; set; } = 1;
}

public sealed class OpsFindingProposeResponse
{
    [JsonPropertyName("findingId")]
    public string? FindingId { get; set; }

    // Executed, ProposalCreated, Blocked, NotSupported, or a terminal autonomy state such as Failed, RolledBack, Indeterminate, or Canceled.
    [JsonPropertyName("status")]
    public string? Status { get; set; }

    [JsonPropertyName("proposalId")]
    public string? ProposalId { get; set; }

    [JsonPropertyName("executionOperationId")]
    public string? ExecutionOperationId { get; set; }

    [JsonPropertyName("message")]
    public string? Message { get; set; }
}

public sealed class OpsFindingAcknowledgeResponse
{
    [JsonPropertyName("findingId")]
    public string? FindingId { get; set; }

    [JsonPropertyName("acknowledgedAt")]
    public DateTimeOffset? AcknowledgedAt { get; set; }

    [JsonPropertyName("acknowledgedBy")]
    public string? AcknowledgedBy { get; set; }
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(OpsFindingsListResponse))]
[JsonSerializable(typeof(OpsFindingProposeResponse))]
[JsonSerializable(typeof(OpsFindingAcknowledgeResponse))]
public sealed partial class OpsFindingsJsonContext : JsonSerializerContext
{
}
