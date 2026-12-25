using System.Globalization;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Validation;

namespace Honua.Console.Shell.Services;

public sealed partial class ServerStudioWorkflowPackageClient
{
    private static StudioWorkflowValidationIssue? FindUnsupportedSetting(StudioWorkflowPackageDraft draft) =>
        ValidateFailureMode(draft) ?? ValidateScheduleMode(draft.Schedule);

    private static StudioWorkflowValidationIssue? ValidateScheduleMode(StudioWorkflowSchedule schedule) =>
        StudioWorkflowValidator.IsSupportedScheduleMode(schedule.Mode)
            ? null
            : new StudioWorkflowValidationIssue
            {
                Severity = "error",
                Scope = "schedule.mode",
                Message = StudioWorkflowValidator.UnsupportedScheduleModeMessage(schedule.Mode)
            };

    private static StudioWorkflowValidationIssue? ValidateFailureMode(StudioWorkflowPackageDraft draft)
    {
        var mode = draft.RetryPolicy.FailureMode;
        var message = mode switch
        {
            StudioWorkflowContractValues.FailureModeRouteEdges => null,
            StudioWorkflowContractValues.FailureModeFailFast when !draft.Edges.Any(edge => edge.Kind == StudioWorkflowContractValues.EdgeKindFailure) => null,
            StudioWorkflowContractValues.FailureModeFailFast => "Fail-fast cannot be combined with Failure edges; remove them or select route-failure-edges.",
            _ => $"Failure mode '{mode}' cannot be executed by this server. Select fail-fast or route-failure-edges."
        };
        return message is null ? null : new StudioWorkflowValidationIssue { Severity = "error", Scope = "retryPolicy.failureMode", Message = message };
    }

    // The server takes the last save, so a change made elsewhere since this draft was read would be overwritten.
    private async Task<StudioWorkflowSaveResult?> FindSaveConflictAsync(StudioWorkflowPackageDraft draft, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(draft.ContentItemId))
        {
            return null;
        }

        var stored = await _api.GetPackageAsync(draft.ContentItemId, cancellationToken).ConfigureAwait(false);
        if (!stored.IsSuccess || stored.Data is null)
        {
            return new StudioWorkflowSaveResult { BindingState = ToBindingState(stored.Issue) };
        }

        if (stored.Data.UpdatedAt == draft.UpdatedAt)
        {
            return null;
        }

        if (draft.UnansweredSave is { } sent && Holds(stored.Data, sent))
        {
            draft.UpdatedAt = stored.Data.UpdatedAt;
            return null;
        }

        var issue = new StudioWorkflowValidationIssue
        {
            Severity = "error",
            Scope = "workflow",
            Message = "The stored workflow has changed since this page last read or saved it, so nothing was saved."
        };
        draft.ValidationIssues = [issue];
        return new StudioWorkflowSaveResult
        {
            ContentItemId = draft.ContentItemId,
            ValidationIssues = [issue],
            Conflict = new StudioWorkflowSaveConflict(stored.Data.Name, stored.Data.UpdatedAt, issue.Message)
        };
    }

    // The server trims the name, the description and the namespace, and stores a blank one as none.
    private static bool Holds(WorkflowPackage stored, SaveWorkflowPackageRequest sent) =>
        stored.Name == sent.Name.Trim()
            && stored.Description == TrimmedOrNone(sent.Description)
            && stored.Namespace == TrimmedOrNone(sent.Namespace)
            && StoredContent.Matches(stored.Graph, sent.Graph)
            && StoredContent.Matches(stored.Metadata ?? EmptyStringMap, sent.Metadata);

    // Any other failure leaves open whether the server stored the request.
    private static bool IsRefusal(WorkflowEndpointIssue? issue) => issue?.StatusCode is >= 400 and < 500 and not 408;

    private static string? TrimmedOrNone(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    // The server publishes a job or a process endpoint as one job, which can neither pass results between steps
    // nor honour the execution settings of a step.
    internal static string? FindModeConflict(StudioWorkflowPackageDraft draft)
    {
        if (MapPublicationTarget(draft.PublicationIntent) == WorkflowPublicationTarget.Schedule)
        {
            return null;
        }

        var edges = draft.Edges.Select(edge => ToExecutableEdge(edge, draft.Nodes)).ToList();
        var reasons = new List<string>();
        if (edges.Any(edge => edge.Kind == WorkflowEdgeKind.Data && !string.IsNullOrWhiteSpace(edge.TargetPort)))
        {
            reasons.Add("steps that use another step's result");
        }

        if (edges.Any(edge => edge.Kind == WorkflowEdgeKind.Failure))
        {
            reasons.Add("failure edges");
        }

        if (draft.Nodes.Any(HasExecutionSettings))
        {
            reasons.Add("steps with retries or other run settings");
        }

        return reasons.Count == 0
            ? null
            : $"The server refuses to publish this workflow in the chosen mode, because it has {string.Join(" and ", reasons)}. Choose Scheduled job without an invocation endpoint, and set a cron schedule.";
    }

    private static bool HasExecutionSettings(StudioWorkflowNode node) =>
        node.RetryPolicy is not null || node.FailurePolicy is WorkflowStepFailurePolicy.Skip
            || node.TimeoutSeconds is not null || node.Condition is not null || node.ForEach is not null;

    private static StudioWorkflowRetryPolicy GlobalRetryFromGraph(WorkflowGraph? graph, StudioWorkflowRetryPolicy? legacy)
    {
        var first = graph?.Nodes?.FirstOrDefault();
        return first?.RetryPolicy is { } retry
            ? new StudioWorkflowRetryPolicy { MaxAttempts = retry.MaxAttempts, BackoffSeconds = retry.InitialDelaySeconds }
            : legacy ?? new StudioWorkflowRetryPolicy { MaxAttempts = 1, BackoffSeconds = 0 };
    }

    private static StepRetryPolicy? SharedRetryFromGraph(WorkflowGraph? graph)
    {
        var policies = (graph?.Nodes ?? []).Select(node => node.RetryPolicy).Distinct().Take(2).ToArray();
        return policies.Length == 1 ? policies[0] : null;
    }

    private static WorkflowNode ToExecutableNode(StudioWorkflowNode node) => new()
    {
        NodeId = node.Id,
        NodeTypeId = node.Type,
        Parameters = new Dictionary<string, string>(node.Configuration, StringComparer.Ordinal),
        RetryPolicy = node.RetryPolicy,
        FailurePolicy = node.FailurePolicy ?? WorkflowStepFailurePolicy.Fail,
        TimeoutSeconds = node.TimeoutSeconds,
        Condition = node.Condition,
        ForEach = node.ForEach,
        WorkerProfile = node.WorkerProfile,
        Metadata = new Dictionary<string, string>(node.Metadata, StringComparer.Ordinal)
        {
            [NodeLabelKey] = node.Label,
            [NodeColumnKey] = node.Column.ToString(CultureInfo.InvariantCulture),
            [NodeRowKey] = node.Row.ToString(CultureInfo.InvariantCulture)
        }
    };

    // Saved drafts can hold these two palette markers. The server reads every entry as a process parameter
    // and rejects names the process does not declare.
    private static Dictionary<string, string> WithoutPaletteMarkers(IReadOnlyDictionary<string, string> stored)
    {
        var parameters = new Dictionary<string, string>(stored, StringComparer.Ordinal);
        if (parameters.GetValueOrDefault(PaletteSourceKey) == PaletteSourceValue
            && parameters.GetValueOrDefault(PaletteStatusKey) == PaletteStatusValue)
        {
            parameters.Remove(PaletteSourceKey);
            parameters.Remove(PaletteStatusKey);
        }

        return parameters;
    }

    private const string PaletteSourceKey = "source";
    private const string PaletteSourceValue = "console-palette";
    private const string PaletteStatusKey = "status";
    private const string PaletteStatusValue = "draft";

    private static WorkflowEdge ToExecutableEdge(StudioWorkflowEdge edge, IReadOnlyList<StudioWorkflowNode> nodes)
    {
        var outputPorts = nodes.FirstOrDefault(node => node.Id == edge.FromNodeId)?.OutputPorts ?? [];
        var inputPorts = nodes.FirstOrDefault(node => node.Id == edge.ToNodeId)?.InputPorts ?? [];
        if (edge.ServerEdge is { } stored)
        {
            // Older drafts can hold the editor's placeholder names or an output's kind. Names on a step type the
            // registry does not list are left alone, because its real ports are unknown.
            return stored with
            {
                SourcePort = IsListed(edge.FromNodeId) ? ArtifactPosition(stored.SourcePort, outputPorts) : stored.SourcePort,
                TargetPort = edge.InputTypedByHand ? null : IsListed(edge.ToNodeId) ? NamedPort(stored.TargetPort, StudioWorkflowEdge.UnnamedInputPort, inputPorts) : stored.TargetPort
            };
        }

        bool IsListed(string nodeId) => nodes.Any(node => node.Id == nodeId && node.InputPorts.Count + node.OutputPorts.Count > 0);

        var isFailure = edge.Kind == StudioWorkflowContractValues.EdgeKindFailure;
        return new WorkflowEdge
        {
            SourceNodeId = edge.FromNodeId,
            TargetNodeId = edge.ToNodeId,
            Kind = isFailure ? WorkflowEdgeKind.Failure : WorkflowEdgeKind.Data,
            SourcePort = isFailure ? null : ArtifactPosition(edge.FromPort, outputPorts),
            TargetPort = isFailure || edge.InputTypedByHand ? null : NamedPort(edge.ToPort, StudioWorkflowEdge.UnnamedInputPort, inputPorts)
        };
    }

    // The registry names an output by its kind, while the server finds a step's result by position or by its own label.
    private static string? ArtifactPosition(string? port, List<string> outputPorts) =>
        outputPorts.FindIndex(output => output == port) is >= 0 and var position
            ? position.ToString(CultureInfo.InvariantCulture)
            : NamedPort(port, StudioWorkflowEdge.UnnamedOutputPort, outputPorts);

    private static string? NamedPort(string? port, string unnamedPort, List<string> declaredPorts) =>
        port == unnamedPort && !declaredPorts.Contains(port) ? null : port;
}
