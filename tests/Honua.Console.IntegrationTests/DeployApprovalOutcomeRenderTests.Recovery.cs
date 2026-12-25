using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed partial class DeployApprovalOutcomeRenderTests
{
    [Fact]
    public async Task FindingsThatWereNotRead_AreNotShownAsNoRecovery()
    {
        using var ctx = new BunitContext();
        var findings = new ScriptedFindingsClient
        {
            Current = OperateSectionResult<OpsFindingsListResponse>.Denied(OperateSectionStatus.Unavailable, "The findings store is not available."),
        };
        ctx.Services.AddSingleton<IConsoleOpsFindingsClient>(findings);
        var panel = Render(ctx, new ScriptedApprovalClient(In(DeployOperationLifecycle.ManualInterventionRequired)));

        Assert.Equal(
            "The findings could not be read completely, so it is not known whether a recovery is recorded for this operation. The findings store is not available.",
            Text(panel.Find("[data-recovery-unread]")));
        Assert.Empty(panel.FindAll("[data-no-recovery-finding]"));

        findings.Current = OperateSectionResult<OpsFindingsListResponse>.Allowed(new() { Findings = [] });
        await panel.Find("[data-look-again]").ClickAsync(new());

        Assert.NotNull(panel.Find("[data-no-recovery-finding]"));
        Assert.Empty(panel.FindAll("[data-recovery-unread]"));
    }

    [Fact]
    public void RecoveryIsLookedUp_WhenTheOperationReachesManualInterventionWhileOpen()
    {
        using var ctx = new BunitContext();
        ctx.Services.AddSingleton<IConsoleOpsFindingsClient>(new ScriptedFindingsClient
        {
            Current = RecoveryFinding(),
        });
        var client = new ScriptedApprovalClient(In(DeployOperationLifecycle.Submitted));
        var panel = Render(ctx, client, TimeSpan.FromMilliseconds(20));

        client.Current = Allowed(In(DeployOperationLifecycle.ManualInterventionRequired));

        panel.WaitForAssertion(
            () => Assert.Equal("Deploy rev-1 again.", Text(panel.Find("[data-manual-intervention-panel] strong"))), Wait);
    }

    [Theory]
    [InlineData("MetadataRelease", "A rollback can be requested with Rollback on this panel. Console does not know whether it will succeed.")]
    [InlineData("Deploy", "First look under All deploy operations for a later deploy of the same target. If there is none, create a new deploy operation for the target.")]
    [InlineData("Migration", "")]
    public void WithoutARecordedRecovery_TheNextStepFitsTheOperation(string kind, string nextStep)
    {
        using var ctx = new BunitContext();
        ctx.Services.AddSingleton<IConsoleOpsFindingsClient>(new ScriptedFindingsClient
        {
            Current = OperateSectionResult<OpsFindingsListResponse>.Allowed(new() { Findings = [] }),
        });

        var panel = Render(ctx, new ScriptedApprovalClient(In(DeployOperationLifecycle.ManualInterventionRequired) with { Kind = kind }));

        Assert.Equal(
            $"No finding records a recovery for this operation, so there is nothing to propose here. {nextStep}".TrimEnd(),
            string.Join(' ', panel.Find("[data-no-recovery-finding]").TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));
    }

    [Fact]
    public async Task RecoveryWhoseFindingIsGone_DoesNotClaimThatTheListWasReadAgain()
    {
        using var ctx = new BunitContext();
        ctx.Services.AddSingleton<IConsoleOpsFindingsClient>(new ScriptedFindingsClient
        {
            Current = RecoveryFinding(),
            Proposed = OperateSectionResult<OpsFindingProposeResponse>.Denied(OperateSectionStatus.Missing, "The list has been refreshed."),
        });
        var panel = Render(ctx, new ScriptedApprovalClient(In(DeployOperationLifecycle.ManualInterventionRequired)));

        await panel.Find("[data-propose-recovery]").ClickAsync(new());

        Assert.Equal(
            "The server no longer has this finding, or the finding no longer has a recovery. Check Approvals before you propose it again.",
            Text(panel.Find("[data-recovery-message]")));
    }

    [Theory]
    [InlineData("Failed", "The server reported the result \"Failed\".")]
    [InlineData("Indeterminate", "The server reported the result \"Indeterminate\".")]
    public async Task RecoveryThatFailed_IsNotShownAsAccepted(string status, string message)
    {
        using var ctx = new BunitContext();
        ctx.Services.AddSingleton<IConsoleOpsFindingsClient>(new ScriptedFindingsClient
        {
            Current = RecoveryFinding(),
            Proposed = OperateSectionResult<OpsFindingProposeResponse>.Allowed(new() { Status = status, ExecutionOperationId = "op-2" }),
        });
        var panel = Render(ctx, new ScriptedApprovalClient(In(DeployOperationLifecycle.ManualInterventionRequired)));

        await panel.Find("[data-propose-recovery]").ClickAsync(new());

        Assert.Equal($"{message} Check Approvals before you propose it again.", Text(panel.Find("[data-recovery-message]")));
        Assert.Empty(panel.FindAll("[data-recovery-executed]"));
    }

    [Theory]
    [InlineData(OperateSectionStatus.Unavailable)]
    [InlineData(OperateSectionStatus.Allowed)]
    public async Task RecordedRecoveryAndItsAnswer_StayWhenTheFindingsCannotBeReadAgain(OperateSectionStatus status)
    {
        using var ctx = new BunitContext();
        var findings = new ScriptedFindingsClient
        {
            Current = RecoveryFinding(),
            Proposed = OperateSectionResult<OpsFindingProposeResponse>.Denied(OperateSectionStatus.Unavailable, "The store is locked."),
        };
        ctx.Services.AddSingleton<IConsoleOpsFindingsClient>(findings);
        var panel = Render(ctx, new ScriptedApprovalClient(In(DeployOperationLifecycle.ManualInterventionRequired)));
        await panel.Find("[data-propose-recovery]").ClickAsync(new());
        findings.Current = status == OperateSectionStatus.Allowed
            ? OperateSectionResult<OpsFindingsListResponse>.Allowed(new() { Findings = [] }, partialResult: true)
            : OperateSectionResult<OpsFindingsListResponse>.Denied(status, "not reachable");

        await panel.Find("[data-look-again]").ClickAsync(new());

        Assert.Equal("Deploy rev-1 again.", Text(panel.Find("[data-manual-intervention-panel] strong")));
        Assert.StartsWith("The store is locked.", Text(panel.Find("[data-recovery-message]")), StringComparison.Ordinal);
        Assert.Equal(LastReadNotice.Text, Text(panel.Find("[data-manual-intervention-panel] [data-not-read-again]")));
        Assert.Empty(panel.FindAll("[data-propose-recovery]"));
    }

    [Fact]
    public async Task AnswerToARecovery_StaysWhenTheOperationMovesOn()
    {
        using var ctx = new BunitContext();
        ctx.Services.AddSingleton<IConsoleOpsFindingsClient>(new ScriptedFindingsClient
        {
            Current = RecoveryFinding(),
            Proposed = OperateSectionResult<OpsFindingProposeResponse>.Allowed(new() { Status = "Executed", ExecutionOperationId = "op-2" }),
        });
        var client = new ScriptedApprovalClient(In(DeployOperationLifecycle.ManualInterventionRequired));
        var panel = Render(ctx, client, TimeSpan.FromMilliseconds(20));
        await panel.Find("[data-propose-recovery]").ClickAsync(new());

        client.Current = Allowed(In(DeployOperationLifecycle.Reconciling));

        panel.WaitForAssertion(() => Assert.Equal("Requested recovery", Text(panel.Find("[data-manual-intervention-panel] h4"))), Wait);
        Assert.NotNull(panel.Find("[data-recovery-executed] [data-correlation-id='op-2']"));
    }

    [Fact]
    public async Task AnswerToARecovery_StaysWhenAPollFailsAndTheNextOneSucceeds()
    {
        using var ctx = new BunitContext();
        ctx.Services.AddSingleton<IConsoleOpsFindingsClient>(new ScriptedFindingsClient { Current = RecoveryFinding(), Proposed = Created() });
        var client = new ScriptedApprovalClient(In(DeployOperationLifecycle.ManualInterventionRequired));
        var panel = Render(ctx, client, TimeSpan.FromMilliseconds(20));
        client.Current = Unread();
        panel.WaitForAssertion(() => Assert.True(panel.Find("[data-propose-recovery]").HasAttribute("disabled")), Wait);
        client.Current = Allowed(In(DeployOperationLifecycle.ManualInterventionRequired));
        panel.WaitForAssertion(() => Assert.False(panel.Find("[data-propose-recovery]").HasAttribute("disabled")), Wait);
        await panel.Find("[data-propose-recovery]").ClickAsync(new());

        client.Current = Unread();
        panel.WaitForAssertion(() => Assert.NotNull(panel.Find("[data-operation-unread]")), Wait);
        Assert.NotNull(panel.Find("[data-recovery-proposal] [data-correlation-id='prop-1']"));
        client.Current = Allowed(In(DeployOperationLifecycle.ManualInterventionRequired));
        panel.WaitForAssertion(() => Assert.Empty(panel.FindAll("[data-operation-unread]")), Wait);

        Assert.NotNull(panel.Find("[data-recovery-proposal] [data-correlation-id='prop-1']"));
        Assert.Empty(panel.FindAll("[data-propose-recovery]"));
    }

    [Fact]
    public async Task ReadAgain_TurnsTheActionsOnOnlyAfterAGoodRead()
    {
        using var ctx = new BunitContext();
        var client = new ScriptedApprovalClient(In(DeployOperationLifecycle.Submitted));
        var panel = Render(ctx, client, TimeSpan.FromMilliseconds(20));
        client.Current = Unread();
        panel.WaitForAssertion(() => Assert.NotNull(panel.Find("[data-operation-unread]")), Wait);
        await client.HoldNextRead().Started.Task.WaitAsync(Wait);
        await panel.Find("[data-read-operation]").ClickAsync(new());
        Assert.True(panel.Find(".operate-deploy-rollback-button").HasAttribute("disabled"));

        client.Current = Allowed(In(DeployOperationLifecycle.Submitted));
        await panel.Find("[data-read-operation]").ClickAsync(new());

        Assert.Empty(panel.FindAll("[data-operation-unread]"));
        Assert.False(panel.Find(".operate-deploy-rollback-button").HasAttribute("disabled"));
    }

    [Fact]
    public async Task AnswerThatArrivesAfterASwitch_IsShownOnlyForItsOwnOperation()
    {
        using var ctx = new BunitContext();
        var answer = new TaskCompletionSource<OperateSectionResult<OpsFindingProposeResponse>>(TaskCreationOptions.RunContinuationsAsynchronously);
        ctx.Services.AddSingleton<IConsoleOpsFindingsClient>(new ScriptedFindingsClient { Current = RecoveryFinding(), Pending = answer.Task });
        var client = new ScriptedApprovalClient(In(DeployOperationLifecycle.ManualInterventionRequired));
        var panel = Render(ctx, client);
        var proposing = panel.Find("[data-propose-recovery]").ClickAsync(new());

        Show(panel, client, In(DeployOperationLifecycle.Submitted) with { OperationId = "op-other" });
        Assert.Empty(panel.FindAll("[data-manual-intervention-panel]"));
        Show(panel, client, In(DeployOperationLifecycle.ManualInterventionRequired));
        Assert.True(panel.Find("[data-propose-recovery]").HasAttribute("disabled"));
        Assert.Equal("The recovery was requested. The server has not answered yet.", Text(panel.Find("[data-recovery-waiting]")));
        Show(panel, client, In(DeployOperationLifecycle.Submitted) with { OperationId = "op-other" });
        answer.SetResult(Created());
        await proposing;

        Assert.Empty(panel.FindAll("[data-manual-intervention-panel]"));
        Show(panel, client, In(DeployOperationLifecycle.ManualInterventionRequired));
        Assert.NotNull(panel.Find("[data-recovery-proposal] [data-correlation-id='prop-1']"));
    }

    [Fact]
    public async Task FindingsCanBeReadAgain_AfterAProposalWasCreated()
    {
        using var ctx = new BunitContext();
        ctx.Services.AddSingleton<IConsoleOpsFindingsClient>(new ScriptedFindingsClient { Current = RecoveryFinding(), Proposed = Created() });
        var panel = Render(ctx, new ScriptedApprovalClient(In(DeployOperationLifecycle.ManualInterventionRequired)));
        await panel.Find("[data-propose-recovery]").ClickAsync(new());

        await panel.Find("[data-look-again]").ClickAsync(new());

        Assert.Equal("status", panel.Find("[data-recovery-proposal]").GetAttribute("role"));
        Assert.Empty(panel.FindAll("[data-propose-recovery]"));
    }

    private static OperateSectionResult<DeployOperationProposal> Unread() =>
        OperateSectionResult<DeployOperationProposal>.Denied(OperateSectionStatus.Unavailable, "not reachable");

    private static void Show(
        IRenderedComponent<OperateDeploymentApprovalPanel> panel, ScriptedApprovalClient client, DeployOperationProposal operation)
    {
        client.Current = Allowed(operation);
        panel.Render(p => p.Add(x => x.OperationId, operation.OperationId));
    }

    private static OperateSectionResult<OpsFindingProposeResponse> Created() =>
        OperateSectionResult<OpsFindingProposeResponse>.Allowed(new() { Status = "ProposalCreated", ProposalId = "prop-1" });

    private static OperateSectionResult<OpsFindingsListResponse> RecoveryFinding() =>
        OperateSectionResult<OpsFindingsListResponse>.Allowed(new()
        {
            Findings = [new() { Id = "finding-1", Subject = new() { OperationId = "op-1" }, RecommendedAction = new() { Summary = "Deploy rev-1 again." } }],
        });

    private sealed class ScriptedFindingsClient : IConsoleOpsFindingsClient
    {
        public required OperateSectionResult<OpsFindingsListResponse> Current { get; set; }
        public OperateSectionResult<OpsFindingProposeResponse>? Proposed { get; init; }
        public Task<OperateSectionResult<OpsFindingProposeResponse>>? Pending { get; init; }

        public Task<OperateSectionResult<OpsFindingsListResponse>> ListAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Current);

        public Task<OperateSectionResult<OpsFindingProposeResponse>> ProposeAsync(string findingId, CancellationToken cancellationToken = default) =>
            Pending ?? Task.FromResult(Proposed ?? throw new InvalidOperationException("No recovery was proposed by this scenario."));
    }
}
