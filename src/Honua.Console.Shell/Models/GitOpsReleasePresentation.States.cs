using Honua.Console.Shell.Services;

namespace Honua.Console.Shell.Models;

// The states of a release as one label and one colour each. What was not read or not compared is neutral, never green.
public static partial class GitOpsReleasePresentation
{
    public const string OperationsMayBeMissing = "Not every release and its operation could be read, so operations may be missing here.";

    private const string Success = "console-state-success";
    private const string Warning = "console-state-warning";
    private const string Danger = "console-state-danger";
    private const string Neutral = "console-state-neutral";

    public static ReleaseStateLabel Findings(GitOpsReleaseProposal proposal) => proposal.HasBlockingFindings switch
    {
        true => new("blocked", Danger),
        false => new("no blocking findings", Success),
        _ => new(string.IsNullOrWhiteSpace(proposal.PackageStatus)
            ? "findings not checked"
            : $"{proposal.PackageStatus}, findings not checked", Neutral)
    };

    public static string ChangeCount(GitOpsReleaseProposal proposal)
    {
        var count = proposal.EntryCount ?? proposal.ChangedResources.Count;
        return count == 1 ? "1 semantic change" : $"{count} semantic changes";
    }

    public static ReleaseStateLabel Alignment(GitOpsReleaseDetail detail) => detail.HasDrift switch
    {
        true => new("drift detected", Warning),
        false => new("all aligned", Success),
        _ => new("not compared", Neutral)
    };

    public static ReleaseStateLabel Alignment(GitOpsEnvironmentMatrixCell cell) => new(cell.DriftLabel, cell.HasDrift switch
    {
        true => Warning,
        false => Success,
        _ => Neutral
    });

    public static ReleaseStateLabel AlignmentCheck(GitOpsReleaseDetail detail) => detail.HasDrift switch
    {
        true => new("Environment drift across targets", Warning),
        false => new("Targets aligned with desired revision", Success),
        _ => new("Not every target was compared with the desired revision", Neutral)
    };

    public static ReleaseStateLabel FindingsCheck(GitOpsReleaseDetail detail)
    {
        if (!detail.CanProposePullRequest)
        {
            return new("Blocking findings present", Danger);
        }

        return detail.Operation is not null
            ? new("No blocking findings", Success)
            : new(detail.IsOperationUnread
                ? "The release operation could not be read, so its findings are not known"
                : "No blocking findings in the package. There is no release operation yet", Neutral);
    }

    public static ReleaseStateLabel Stage(GitOpsReleaseDetail detail)
    {
        if (detail.Operation is not { } operation)
        {
            return detail.IsOperationUnread ? new("operation not read", Neutral) : BeforeStart(detail);
        }

        var lifecycle = DeployOperationPresentation.MapLifecycle(operation.Status);
        return lifecycle switch
        {
            DeployOperationLifecycle.Succeeded => new("applied", Success),
            DeployOperationLifecycle.Planned or DeployOperationLifecycle.AwaitingApproval when operation.HasBlockers =>
                BeforeStart(detail),
            _ => new(DeployOperationPresentation.Label(lifecycle), DeployOperationPresentation.StateClass(lifecycle))
        };
    }

    public static GitOpsTimelineStatus TimelineStatus(DeployOperationLifecycle lifecycle) => lifecycle switch
    {
        DeployOperationLifecycle.Planned or DeployOperationLifecycle.AwaitingApproval => GitOpsTimelineStatus.Pending,
        DeployOperationLifecycle.Submitted or DeployOperationLifecycle.Reconciling or DeployOperationLifecycle.RollbackRequested =>
            GitOpsTimelineStatus.Running,
        DeployOperationLifecycle.Succeeded => GitOpsTimelineStatus.Succeeded,
        DeployOperationLifecycle.Failed or DeployOperationLifecycle.ManualInterventionRequired => GitOpsTimelineStatus.Failed,
        DeployOperationLifecycle.RolledBack => GitOpsTimelineStatus.RolledBack,
        _ => GitOpsTimelineStatus.Unknown,
    };

    // A release can have a separate deploy operation, which can finish before the release reports it.
    public static string? DeployAhead(GitOpsReleaseDetail detail, DeployOperationProposal? read)
    {
        if (detail.Operation is not { } operation || read is not { IsTerminal: true }
            || read.OperationId == operation.OperationId || read.OperationId != operation.DeployOperationId)
        {
            return null;
        }

        var release = DeployOperationPresentation.MapLifecycle(operation.Status);
        return DeployOperationPresentation.IsTerminal(release)
            ? null
            : $"The deploy operation was read as {DeployOperationPresentation.Label(read.Lifecycle)}. "
                + $"The release itself was last read as {DeployOperationPresentation.Label(release)}.";
    }

    public static string PullRequestNote(GitOpsReleaseDetail detail) => detail.IsOperationUnread
        ? "The release operation could not be read, so it is not known whether a Git PR is open. The preview above reflects the proposed change set."
        : "There is no release operation, so none has opened a Git PR. The preview above reflects the proposed change set.";

    public static string MissingRollbackPlan(GitOpsReleaseDetail detail)
    {
        if (detail.Operation is not null)
        {
            return "The release operation did not report a rollback plan.";
        }

        return detail.IsOperationUnread
            ? "The release operation could not be read, so its rollback plan is not known."
            : "There is no release operation, so there is no rollback plan.";
    }

    public static bool IsOperationUnread(OperateSectionResult<GitOpsReleaseDetail> read) =>
        read is not { IsAllowed: true, Value.IsOperationUnread: false };

    private static ReleaseStateLabel BeforeStart(GitOpsReleaseDetail detail) =>
        detail.CanProposePullRequest ? new("preflight", "console-state-info") : new("blocked", Danger);
}

public sealed record ReleaseStateLabel(string Text, string CssClass);
