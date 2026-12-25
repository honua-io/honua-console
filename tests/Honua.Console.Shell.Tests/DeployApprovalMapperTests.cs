using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.Shell.Tests;

public sealed class DeployApprovalMapperTests
{
    [Theory]
    [InlineData("Planned", DeployOperationLifecycle.Planned)]
    [InlineData("AwaitingApproval", DeployOperationLifecycle.AwaitingApproval)]
    [InlineData("awaiting-approval", DeployOperationLifecycle.AwaitingApproval)]
    [InlineData("Submitted", DeployOperationLifecycle.Submitted)]
    [InlineData("Reconciling", DeployOperationLifecycle.Reconciling)]
    [InlineData("Succeeded", DeployOperationLifecycle.Succeeded)]
    [InlineData("Failed", DeployOperationLifecycle.Failed)]
    [InlineData("RolledBack", DeployOperationLifecycle.RolledBack)]
    [InlineData("rolled-back", DeployOperationLifecycle.RolledBack)]
    [InlineData("ManualInterventionRequired", DeployOperationLifecycle.ManualInterventionRequired)]
    [InlineData("something-new", DeployOperationLifecycle.Unknown)]
    [InlineData("", DeployOperationLifecycle.Unknown)]
    public void MapLifecycle_MapsServerStatusOneToOne(string raw, DeployOperationLifecycle expected)
    {
        Assert.Equal(expected, DeployOperationPresentation.MapLifecycle(raw));
    }

    [Theory]
    [InlineData("javascript:void(0)")]
    [InlineData("data:text/html,pr")]
    [InlineData("git.example/pr/77")]
    public void PullRequestLink_IsDroppedUnlessItIsAnAbsoluteWebUrl(string prUrl)
    {
        var response = new DeployOperationResponse
        {
            OperationId = "op-78",
            Kind = "Deploy",
            Status = "AwaitingApproval",
            MetadataRelease = new MetadataReleaseContextResponse { PackageId = "pkg-2", PrUrl = prUrl },
        };

        Assert.Null(DeployApprovalMapper.MapProposal(response).PrUrl);
        Assert.Null(GitOpsReleaseMapper.MapOperation(response).PrUrl);
    }

    [Theory]
    [InlineData("javascript:void(0)", null)]
    [InlineData("/operate/events?jobId=7", "/operate/events?jobId=7")]
    [InlineData("https://server.example/plan/77", "https://server.example/plan/77")]
    public void EvidenceLink_KeepsOnlyWebUrlsAndAppRoutes(string uri, string? expected)
    {
        var response = new DeployOperationResponse
        {
            OperationId = "op-79",
            Status = "AwaitingApproval",
            MetadataRelease = new MetadataReleaseContextResponse
            {
                PackageId = "pkg-3",
                EvidenceRefs = [new MetadataEvidenceRefResponse { Kind = "deploy-plan", RefId = "plan:79", Uri = uri }],
            },
        };

        var evidence = Assert.Single(DeployApprovalMapper.MapProposal(response).Evidence);
        Assert.Equal("plan:79", evidence.RefId);
        Assert.Equal(expected, evidence.Uri);
    }

    [Fact]
    public void MapProposal_ProjectsCoreFieldsAndRollbackPlan()
    {
        var response = new DeployOperationResponse
        {
            OperationId = "op-77",
            Kind = "Deploy",
            Status = "AwaitingApproval",
            Priority = "high",
            RequestedBy = "honua-devops",
            Reason = "Promote parcels to prod",
            Warnings = ["smoke window is short"],
            BlockingReasons = [],
            CreatedAt = DateTimeOffset.UnixEpoch,
            UpdatedAt = DateTimeOffset.UnixEpoch.AddMinutes(5),
            MetadataRelease = new MetadataReleaseContextResponse
            {
                PackageId = "pkg-1",
                PrUrl = "https://git.example/pr/77",
                CommitSha = "abc123",
                DesiredRevision = "rev-77",
                TargetEnvironment = "prod",
                EvidenceRefs =
                [
                    new MetadataEvidenceRefResponse { Kind = "deploy-plan", RefId = "plan:77", Uri = "https://server.example/plan/77" },
                ],
                RollbackPlan = new MetadataRollbackPlanResponse
                {
                    Class = "snapshot-required",
                    IsDataAffecting = true,
                    RequiresExplicitApproval = false,
                    Steps = ["restore snapshot"],
                    EvidenceRequired = ["backup-id"],
                    ApprovalPolicyRef = "policy/rollback-prod",
                },
            },
        };

        var proposal = DeployApprovalMapper.MapProposal(response);

        Assert.Equal("op-77", proposal.OperationId);
        Assert.Equal(DeployOperationLifecycle.AwaitingApproval, proposal.Lifecycle);
        Assert.True(proposal.IsAwaitingApproval);
        Assert.Equal("prod", proposal.Environment);
        Assert.Equal("rev-77", proposal.DesiredRevision);
        Assert.Equal("https://git.example/pr/77", proposal.PrUrl);
        Assert.Single(proposal.Evidence);
        Assert.Equal("deploy-plan", proposal.Evidence[0].Kind);

        Assert.NotNull(proposal.RollbackPlan);
        Assert.Equal(GitOpsRollbackClassification.SnapshotRequired, proposal.RollbackPlan!.Classification);
        Assert.True(proposal.RollbackPlan.IsDataAffecting);
        // Data-affecting always requires confirmation even when the server field says false.
        Assert.True(proposal.RollbackPlan.RequiresConfirmation);
    }

    [Fact]
    public void MapProposal_WhenNoMetadataRelease_DegradesToUnknownWithoutThrowing()
    {
        var response = new DeployOperationResponse
        {
            OperationId = "op-bare",
            Kind = "Deploy",
            Status = "Planned",
        };

        var proposal = DeployApprovalMapper.MapProposal(response);

        Assert.Equal("unknown", proposal.Environment);
        Assert.Equal("unknown", proposal.DesiredRevision);
        Assert.Null(proposal.RollbackPlan);
        Assert.Empty(proposal.Evidence);
        Assert.False(proposal.IsAwaitingApproval);
    }

    [Fact]
    public void MapProposal_WhenTargetPresentButNoMetadataRelease_UsesTargetForEnvironmentAndRevision()
    {
        // A server-upgrade (Deploy-kind) operation carries Target, not MetadataRelease.
        var response = new DeployOperationResponse
        {
            OperationId = "op-upgrade-1",
            Kind = "Deploy",
            Status = "ManualInterventionRequired",
            Priority = "Normal",
            Target = new DeployPlanTargetResponse
            {
                TargetId = "prod-serving-1",
                TargetKind = "Serving",
                Backend = "kubernetes",
                Environment = "prod",
                TargetName = "prod-serving",
                CurrentRevision = "1.5.0",
                DesiredRevision = "1.6.0",
            },
        };

        var proposal = DeployApprovalMapper.MapProposal(response);

        Assert.Equal("prod", proposal.Environment);
        Assert.Equal("1.6.0", proposal.DesiredRevision);
        Assert.Equal("1.5.0", proposal.CurrentRevision);
        Assert.Equal("prod-serving", proposal.Service);
        Assert.Equal(DeployOperationLifecycle.ManualInterventionRequired, proposal.Lifecycle);
    }

    [Fact]
    public void MapProposal_WhenBothTargetAndMetadataReleaseAbsent_DesiredRevisionIsUnknownNotEmpty()
    {
        // An absent revision must never be read as a real empty-string revision.
        var response = new DeployOperationResponse
        {
            OperationId = "op-degenerate",
            Kind = "Migration",
            Status = "Planned",
        };

        var proposal = DeployApprovalMapper.MapProposal(response);

        Assert.Equal("unknown", proposal.DesiredRevision);
        Assert.NotEqual(string.Empty, proposal.DesiredRevision);
    }

    [Fact]
    public void PhaseAndErrorOfTheServer_AreKept()
    {
        var proposal = DeployApprovalMapper.MapProposal(new DeployOperationResponse
        {
            OperationId = "op-failed",
            Kind = "Deploy",
            Status = "Failed",
            CurrentPhase = "admission",
            ErrorMessage = "No deploy backend is registered.",
        });

        Assert.Equal(("admission", "No deploy backend is registered."), (proposal.CurrentPhase, proposal.ErrorMessage));
    }

    [Fact]
    public void Proposal_RollbackEligibility_TracksLifecycle()
    {
        Assert.True(SampleWith(DeployOperationLifecycle.Submitted).IsRollbackEligible);
        Assert.True(SampleWith(DeployOperationLifecycle.Succeeded).IsRollbackEligible);
        Assert.False(SampleWith(DeployOperationLifecycle.AwaitingApproval).IsRollbackEligible);
        Assert.False(SampleWith(DeployOperationLifecycle.RolledBack).IsRollbackEligible);
        Assert.True(SampleWith(DeployOperationLifecycle.Succeeded).IsTerminal);
        Assert.False(SampleWith(DeployOperationLifecycle.Reconciling).IsTerminal);
    }

    [Theory]
    [InlineData("Deploy", DeployOperationLifecycle.Succeeded)]
    [InlineData("MetadataRelease", DeployOperationLifecycle.Failed)]
    [InlineData("MetadataRelease", DeployOperationLifecycle.ManualInterventionRequired)]
    public void Rollback_IsOfferedWhereTheServerStartsOne(string kind, DeployOperationLifecycle lifecycle) =>
        Assert.True((SampleWith(lifecycle) with { Kind = kind }).IsRollbackEligible);

    [Theory]
    [InlineData("Deploy", DeployOperationLifecycle.Failed)]
    [InlineData("Deploy", DeployOperationLifecycle.ManualInterventionRequired)]
    [InlineData("Migration", DeployOperationLifecycle.Succeeded)]
    [InlineData("CoordinatedRelease", DeployOperationLifecycle.Submitted)]
    public void Rollback_IsNotOfferedWhereTheServerStartsNone(string kind, DeployOperationLifecycle lifecycle) =>
        Assert.False((SampleWith(lifecycle) with { Kind = kind }).IsRollbackEligible);

    [Fact]
    public void PhaseAndError_AreMappedForBothViewsOfAnOperation()
    {
        var response = new DeployOperationResponse
        {
            OperationId = "op-failed",
            Kind = "Deploy",
            Status = "Failed",
            CurrentPhase = "admission-refused",
            ErrorMessage = "No deploy backend is registered.",
        };

        var approval = DeployApprovalMapper.MapProposal(response);
        var release = GitOpsReleaseMapper.MapOperation(response);

        Assert.Equal(("admission-refused", "No deploy backend is registered."), (approval.CurrentPhase, approval.ErrorMessage));
        Assert.Equal(("admission-refused", "No deploy backend is registered."), (release.CurrentPhase, release.ErrorMessage));
    }

    private static DeployOperationProposal SampleWith(DeployOperationLifecycle lifecycle) => new(
        OperationId: "op",
        Lifecycle: lifecycle,
        RawStatus: lifecycle.ToString(),
        Kind: "Deploy",
        Priority: "normal",
        Service: "svc",
        Environment: "prod",
        DesiredRevision: "rev",
        CurrentRevision: null,
        Action: "deploy",
        ChangeSummary: "summary",
        RequestedBy: null,
        Reason: null,
        PrUrl: null,
        CommitSha: null,
        Evidence: [],
        RollbackPlan: null,
        Warnings: [],
        BlockingReasons: [],
        CreatedAt: DateTimeOffset.UnixEpoch,
        UpdatedAt: DateTimeOffset.UnixEpoch);
}
