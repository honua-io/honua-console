using System.Text.Json;
using System.Text.Json.Serialization;
using Honua.Console.Contracts;

namespace Honua.Console.Shell.Models;

public static class StudioWorkflowContractValues
{
    public const string PackageType = "workflow.package";
    public const string SchemaVersion = "workflow.package/v1";
    public const string ContentItemType = "workflow";
    public const string DryRunJobKind = "workflow_dry_run";
    public const string PublicationJobKind = "batch_publication";

    public const string NodeCategorySource = "source";
    public const string NodeCategoryTransform = "transform";
    public const string NodeCategorySink = "sink";

    public const string FailureModeRouteEdges = "route-failure-edges";
    public const string FailureModeFailFast = "fail-fast";

    public const string EdgeKindSuccess = "success";
    public const string EdgeKindFailure = "failure";

    public const string PublicationModeBatchWorkflow = "batch-workflow";
    public const string PublicationModeScheduledJob = "scheduled-job";
    public const string PublicationModeProcessEndpoint = "process-endpoint";
}

public sealed class StudioWorkflowPackageDraft
{
    public bool HasMixedRetryPolicies => Nodes.Select(node => node.RetryPolicy).Distinct().Skip(1).Any();

    public StepRetryPolicy? RetryPolicyForNewStep()
    {
        if (Nodes.Count == 0)
        {
            return RetryPolicy.ApplyTo(StoredRetryPolicy);
        }

        return HasMixedRetryPolicies ? null : Nodes[0].RetryPolicy;
    }

    // The policy all steps had when the workflow was opened. It holds the settings the page does not show.
    public StepRetryPolicy? StoredRetryPolicy { get; set; }

    public void ApplyRetryToAllNodes()
    {
        var shared = RetryPolicy.ApplyTo(StoredRetryPolicy);
        foreach (var node in Nodes)
        {
            node.RetryPolicy = shared;
        }
    }

    public bool HasOnlyUnusedRetrySettings =>
        Nodes.Any(node => node.RetryPolicy is not null) && Nodes.All(node => node.RetryPolicy is null or { MaxAttempts: <= 1 });

    public void RemoveRetrySettings()
    {
        RetryPolicy.MaxAttempts = 1;
        RetryPolicy.BackoffSeconds = 0;
        StoredRetryPolicy = null;
        ApplyRetryToAllNodes();
    }

    // The last save the server neither confirmed nor refused. It may have been stored all the same.
    internal SaveWorkflowPackageRequest? UnansweredSave { get; set; }

    public string DraftId { get; set; } = string.Empty;
    public string ContentItemId { get; set; } = string.Empty;
    public string CurrentVersionId { get; set; } = string.Empty;
    public int VersionNumber { get; set; }
    public string PackageType { get; set; } = StudioWorkflowContractValues.PackageType;
    public string SchemaVersion { get; set; } = StudioWorkflowContractValues.SchemaVersion;
    public string Title { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;

    // Stored values the editor does not show. The server replaces them on every save, so they are sent back.
    public string? Namespace { get; set; } = "studio.workflow";
    public IReadOnlyDictionary<string, string> Metadata { get; set; } =
        new Dictionary<string, string>(StringComparer.Ordinal) { ["console.origin"] = "studio-workflow-editor" };
    public IReadOnlyDictionary<string, string> EditorMetadata { get; set; } = new Dictionary<string, string>();
    public Dictionary<string, JsonElement>? UnknownAuthoringState { get; set; }
    public string? WorkerProfile { get; set; }

    // Replaced connections that could not be told apart on opening. They stay recorded while the typed value does.
    public IReadOnlyList<StudioWorkflowReplacedWire> UnrestoredWires { get; set; } = [];

    public string WorkspaceId { get; set; } = "workspace-honua-demo";
    public string Owner { get; set; } = "builder@honua.example";
    public List<StudioWorkflowNode> Nodes { get; set; } = [];
    public List<StudioWorkflowEdge> Edges { get; set; } = [];
    public StudioWorkflowSchedule Schedule { get; set; } = new();
    public StudioWorkflowRetryPolicy RetryPolicy { get; set; } = new();
    public StudioWorkflowPublicationIntent PublicationIntent { get; set; } = new();
    public List<StudioWorkflowOutputSchema> OutputSchemas { get; set; } = [];
    public List<StudioWorkflowValidationIssue> ValidationIssues { get; set; } = [];
    public List<string> Warnings { get; set; } = [];
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LastSavedAt { get; set; }
}

public sealed class StudioWorkflowDraftSummary
{
    public string DraftId { get; set; } = string.Empty;
    public string ContentItemId { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string PackageType { get; set; } = StudioWorkflowContractValues.PackageType;
    public int VersionNumber { get; set; }
    public string PublicationMode { get; set; } = StudioWorkflowContractValues.PublicationModeBatchWorkflow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

// Missing-binding, unsupported or forbidden surface for the workflow editor: when the workflow data
// cannot bind to a real honua-server, the editor renders this shared blocked surface (charter sections 5
// and 11) instead of seeded workflow data.
public sealed record StudioWorkflowBindingState(string Surface, string State, string Contract, string Detail);

public sealed record StudioWorkflowEditorContext(
    StudioWorkflowBindingState? BindingState,
    IReadOnlyList<StudioWorkflowNodeDefinition> NodeDefinitions,
    StudioWorkflowPackageDraft? Draft);

public sealed class StudioWorkflowNodeDefinition
{
    public string Type { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;
    public IReadOnlyList<WorkflowNodeParameterSchema> Parameters { get; set; } = [];
    public List<string> InputPorts { get; set; } = [];
    public List<string> OutputPorts { get; set; } = [];
}

public sealed class StudioWorkflowNode
{
    public string Id { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public int Column { get; set; }
    public int Row { get; set; }
    public List<string> InputPorts { get; set; } = [];
    public List<string> OutputPorts { get; set; } = [];
    public StepRetryPolicy? RetryPolicy { get; set; }
    public WorkflowStepFailurePolicy? FailurePolicy { get; set; }
    public int? TimeoutSeconds { get; set; }
    public WorkflowStepCondition? Condition { get; set; }
    public WorkflowForEachSpec? ForEach { get; set; }
    public Dictionary<string, string> Configuration { get; set; } = new(StringComparer.Ordinal);

    // Stored values the editor does not show. The server replaces them on every save, so they are sent back.
    public string? WorkerProfile { get; set; }
    public IReadOnlyDictionary<string, string> Metadata { get; set; } = new Dictionary<string, string>();
}

public sealed record StudioWorkflowReplacedWire(string FromNodeId, string ToNodeId, string Input)
{
    public int? Position { get; init; }
    public string? SourcePort { get; init; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? UnknownProperties { get; init; }

    public bool IsTyped(IEnumerable<StudioWorkflowNode> nodes) =>
        nodes.Any(node => node.Id == ToNodeId && node.Configuration.ContainsKey(Input));
}

public sealed class StudioWorkflowEdge
{
    // The editor shows these names for an end that names no server port.
    public const string UnnamedOutputPort = "out";
    public const string UnnamedInputPort = "in";

    // The stored edge this one was read from. The editor cannot change an edge, so a save sends it back as it was.
    public WorkflowEdge? ServerEdge { get; init; }

    // At run time the server puts the earlier step's result over any typed value, so an edge whose input was
    // typed by hand is sent as ordering only.
    public bool InputTypedByHand { get; set; }

    // The record this edge was restored from, if any.
    public StudioWorkflowReplacedWire? ReplacedWire { get; init; }

    public string Id { get; set; } = string.Empty;
    public string FromNodeId { get; set; } = string.Empty;
    public string ToNodeId { get; set; } = string.Empty;
    public string FromPort { get; set; } = UnnamedOutputPort;
    public string ToPort { get; set; } = UnnamedInputPort;
    public string Kind { get; set; } = StudioWorkflowContractValues.EdgeKindSuccess;
    public string Label { get; set; } = string.Empty;
}

// Keeps properties this version does not know, so a save sends them back.
public abstract class StudioWorkflowStoredValue
{
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? UnknownProperties { get; set; }
}

public sealed class StudioWorkflowSchedule
{
    public const string ManualMode = "manual";
    public const string CronMode = "cron";

    public string Mode { get; set; } = "manual";
    public string Cron { get; set; } = "0 6 * * *";
    public string TimeZone { get; set; } = "Pacific/Honolulu";
    public bool Enabled { get; set; } = true;
}

public sealed class StudioWorkflowRetryPolicy
{
    private const double FixedBackoffMultiplier = 1;

    public StepRetryPolicy ToExecutionPolicy() => new()
    {
        MaxAttempts = MaxAttempts,
        InitialDelaySeconds = BackoffSeconds,
        BackoffMultiplier = FixedBackoffMultiplier,
        MaxDelaySeconds = Math.Max(1, BackoffSeconds)
    };

    // One attempt means no retry, and a step without a policy can also be published as a single job.
    public StepRetryPolicy? ApplyTo(StepRetryPolicy? stored)
    {
        if (MaxAttempts <= 1)
        {
            return null;
        }

        return stored is null
            ? ToExecutionPolicy()
            : stored with
            {
                MaxAttempts = MaxAttempts,
                InitialDelaySeconds = BackoffSeconds,
                MaxDelaySeconds = LongestDelay(stored)
            };
    }

    private int LongestDelay(StepRetryPolicy stored) =>
        stored.MaxDelaySeconds <= 0 || BackoffSeconds == stored.InitialDelaySeconds
            ? stored.MaxDelaySeconds
            : Math.Max(stored.MaxDelaySeconds, BackoffSeconds);

    public int MaxAttempts { get; set; } = 1;
    public int BackoffSeconds { get; set; }
    public string FailureMode { get; set; } = StudioWorkflowContractValues.FailureModeRouteEdges;
}

public sealed class StudioWorkflowPublicationIntent : StudioWorkflowStoredValue
{
    public string Mode { get; set; } = StudioWorkflowContractValues.PublicationModeBatchWorkflow;
    public string RouteSlug { get; set; } = "parcel-nightly-normalizer";
    public bool ExposeInvocationEndpoint { get; set; }
}

public sealed class StudioWorkflowOutputSchema : StudioWorkflowStoredValue
{
    public string Name { get; set; } = string.Empty;
    public string SinkNodeId { get; set; } = string.Empty;
    public List<StudioWorkflowOutputField> Fields { get; set; } = [];
}

public sealed class StudioWorkflowOutputField : StudioWorkflowStoredValue
{
    public string Name { get; set; } = string.Empty;
    public string Type { get; set; } = "string";
    public bool Nullable { get; set; }
}

public sealed class StudioWorkflowValidationIssue
{
    public string Severity { get; set; } = "warning";
    public string Scope { get; set; } = "package";
    public string Message { get; set; } = string.Empty;
}

public sealed record StudioWorkflowSaveConflict(string StoredTitle, DateTimeOffset StoredAt, string Detail);

public sealed class StudioWorkflowSaveResult
{
    // Set when the stored workflow is not the one the draft is based on, so nothing was saved.
    public StudioWorkflowSaveConflict? Conflict { get; init; }

    public string ContentItemId { get; set; } = string.Empty;
    public string VersionId { get; set; } = string.Empty;
    public int VersionNumber { get; set; }
    public string PackageType { get; set; } = StudioWorkflowContractValues.PackageType;
    public string ContentItemType { get; set; } = StudioWorkflowContractValues.ContentItemType;
    public string Contract { get; set; } = "content-version/v1";
    public IReadOnlyList<StudioWorkflowValidationIssue> ValidationIssues { get; set; } = [];

    public StudioWorkflowBindingState? BindingState { get; set; }
}

public sealed class StudioWorkflowDryRunResult
{
    public IReadOnlyList<StudioWorkflowValidationIssue> ValidationIssues { get; set; } = [];

    public string JobId { get; set; } = string.Empty;
    public string JobKind { get; set; } = StudioWorkflowContractValues.DryRunJobKind;
    public string Status { get; set; } = "queued";
    public int SampleRows { get; set; }
    public IReadOnlyList<string> Logs { get; set; } = [];
    public IReadOnlyList<string> Artifacts { get; set; } = [];
    public IReadOnlyList<StudioWorkflowOutputSchema> OutputSchemas { get; set; } = [];
    public string OperateJobUrl { get; set; } = string.Empty;
    public string OperateEventsUrl { get; set; } = string.Empty;

    public StudioWorkflowBindingState? BindingState { get; set; }
}

public sealed class StudioWorkflowPublishResult
{
    public string PublicationId { get; set; } = string.Empty;
    public string ContentItemId { get; set; } = string.Empty;
    public string VersionId { get; set; } = string.Empty;
    public string JobId { get; set; } = string.Empty;
    public string JobKind { get; set; } = StudioWorkflowContractValues.PublicationJobKind;
    public string Status { get; set; } = "queued";
    public string Mode { get; set; } = StudioWorkflowContractValues.PublicationModeBatchWorkflow;
    public string? InvocationEndpoint { get; set; }
    public IReadOnlyList<StudioWorkflowValidationIssue> ValidationIssues { get; set; } = [];
    public string OperateJobUrl { get; set; } = string.Empty;
    public string OperateEventsUrl { get; set; } = string.Empty;

    public StudioWorkflowBindingState? BindingState { get; set; }
}

public sealed class StudioWorkflowJobEvidence
{
    public string JobId { get; set; } = string.Empty;
    public string JobKind { get; set; } = string.Empty;
    public string Status { get; set; } = "queued";
    public string DraftId { get; set; } = string.Empty;
    public string ContentItemId { get; set; } = string.Empty;
    public string VersionId { get; set; } = string.Empty;
    public IReadOnlyList<string> Logs { get; set; } = [];
    public IReadOnlyList<string> Artifacts { get; set; } = [];
    public IReadOnlyList<StudioWorkflowOutputSchema> OutputSchemas { get; set; } = [];
    public string OperateJobUrl { get; set; } = string.Empty;
    public string OperateEventsUrl { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
