using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.Shell.Tests;

public sealed class GitOpsReleaseStateTests
{
    private const string Success = "console-state-success";
    private const string Warning = "console-state-warning";
    private const string Danger = "console-state-danger";
    private const string Neutral = "console-state-neutral";

    [Fact]
    public void Findings_ThatWereNotReadAreNotShownAsNone()
    {
        var unread = Proposal with { HasBlockingFindings = null, PackageStatus = "ready" };

        Assert.Equal(new ReleaseStateLabel("ready, findings not checked", Neutral), GitOpsReleasePresentation.Findings(unread));
        Assert.Equal(
            new ReleaseStateLabel("blocked", Danger),
            GitOpsReleasePresentation.Findings(unread with { HasBlockingFindings = true }));
        Assert.Equal(
            new ReleaseStateLabel("no blocking findings", Success),
            GitOpsReleasePresentation.Findings(unread with { HasBlockingFindings = false }));
    }

    [Theory]
    [InlineData("Succeeded", "applied", Success)]
    [InlineData("Failed", "failed", Danger)]
    [InlineData("AwaitingApproval", "awaiting approval", Warning)]
    public void Stage_FollowsTheStatusTheServerSends(string status, string text, string cssClass) =>
        Assert.Equal(new ReleaseStateLabel(text, cssClass), GitOpsReleasePresentation.Stage(Detail with { Operation = InStatus(status) }));

    [Theory]
    [InlineData(OperateSectionStatus.Missing, "preflight", "No blocking findings in the package. There is no release operation yet")]
    [InlineData(OperateSectionStatus.Unavailable, "operation not read", "The release operation could not be read, so its findings are not known")]
    [InlineData(OperateSectionStatus.Forbidden, "operation not read", "The release operation could not be read, so its findings are not known")]
    public void MissingAndUnreadOperations_AreToldApart(OperateSectionStatus status, string stage, string findings)
    {
        var detail = Detail with { Operation = null, OperationStatus = status };

        Assert.Equal(stage, GitOpsReleasePresentation.Stage(detail).Text);
        Assert.Equal(new ReleaseStateLabel(findings, Neutral), GitOpsReleasePresentation.FindingsCheck(detail));
    }

    [Theory]
    [InlineData("ManualInterventionRequired", GitOpsTimelineStatus.Failed)]
    [InlineData("manual-intervention-required", GitOpsTimelineStatus.Failed)]
    [InlineData("rolled_back", GitOpsTimelineStatus.RolledBack)]
    [InlineData("AwaitingApproval", GitOpsTimelineStatus.Pending)]
    [InlineData("Planned", GitOpsTimelineStatus.Pending)]
    [InlineData("SomethingNew", GitOpsTimelineStatus.Unknown)]
    [InlineData("", GitOpsTimelineStatus.Unknown)]
    public void Timeline_AgreesWithTheStatusOfTheOperation(string status, GitOpsTimelineStatus expected)
    {
        var operation = GitOpsReleaseMapper.MapOperation(new DeployOperationResponse { OperationId = "op-9", Status = status });

        Assert.Equal(expected, operation.Timeline.Single(step => step.Stage == "CI/GitOps").Status);
    }

    [Fact]
    public void Alignment_IsKnownOnlyWhenEveryTargetWasCompared()
    {
        var aligned = new GitOpsEnvironmentMatrixCell("prod", GitOpsTargetBindingState.Bound, 77, 77);
        var behind = aligned with { CurrentRevision = 70 };
        var unread = aligned with { BindingState = GitOpsTargetBindingState.EnvironmentUnavailable, CurrentRevision = null };

        Assert.Equal(new ReleaseStateLabel("all aligned", Success), AlignmentOf(aligned));
        Assert.Equal(new ReleaseStateLabel("drift detected", Warning), AlignmentOf(aligned, unread, behind));
        Assert.Equal(new ReleaseStateLabel("not compared", Neutral), AlignmentOf(aligned, unread));
        Assert.Equal(new ReleaseStateLabel("not compared", Neutral), AlignmentOf());
        Assert.Equal(
            "Not every target was compared with the desired revision",
            GitOpsReleasePresentation.AlignmentCheck(Detail with { EnvironmentMatrix = [] }).Text);
    }

    [Fact]
    public void StateThatWasReadLater_IsUsedInTheTimelineTheStageAndTheBlockers()
    {
        var release = GitOpsReleaseMapper.MapOperation(new DeployOperationResponse
        {
            OperationId = "op-9",
            Status = "Reconciling",
            MetadataRelease = new() { CurrentStage = "ci", Blockers = ["gate closed"] },
        });
        var read = ReadAs("Failed") with { CurrentPhase = "apply", BlockingReasons = ["quota", "gate closed"] };

        var shown = (Detail with { Operation = release }).WithStateOf(read).Operation!;

        Assert.Equal(("Failed", "apply"), (shown.Status, shown.CurrentStage));
        Assert.Equal(["gate closed", "quota"], shown.Blockers);
        Assert.Equal(
            [new("Git PR", GitOpsTimelineStatus.Pending, null), new("CI/GitOps", GitOpsTimelineStatus.Failed, "apply")],
            shown.Timeline);
        Assert.Equal("ci", (Detail with { Operation = release }).WithStateOf(ReadAs("Reconciling")).Operation!.CurrentStage);
    }

    [Fact]
    public void ManualRollback_IsNotReady()
    {
        var plan = new GitOpsRollbackPlan(GitOpsRollbackClassification.Manual, false, false, ["call the operator"], [], null);

        Assert.False(plan.IsRollbackReady);
    }

    private static DeployOperationProposal ReadAs(string status) =>
        DeployApprovalMapper.MapProposal(new DeployOperationResponse { OperationId = "op-9", Status = status });

    private static ReleaseStateLabel AlignmentOf(params GitOpsEnvironmentMatrixCell[] cells) =>
        GitOpsReleasePresentation.Alignment(Detail with { EnvironmentMatrix = cells });

    private static GitOpsReleaseOperation InStatus(string status) => new(
        "op-9", status, "ci", null, null, null, null, "prod", "77", [], [], [], null);

    private static GitOpsReleaseProposal Proposal => new(
        "package-1", "Promote parcels", "summary", "staging", ["prod"], "rev-77", [], GitOpsRollbackClassification.MetadataOnly, false);

    private static GitOpsReleaseDetail Detail => new(
        Proposal, [], InStatus("Reconciling"), OperateSectionStatus.Allowed, string.Empty, []);
}
