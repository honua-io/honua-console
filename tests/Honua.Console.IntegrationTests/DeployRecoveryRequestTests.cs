using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed class DeployRecoveryRequestTests
{
    private const string OfferedAgainAfter = "The recovery is offered again only after the proposal was read as rejected or expired.";
    private const string CancelledAfterStart = "Approved replay was cancelled after canonical dispatch began.";

    [Theory]
    [InlineData(ConsoleProposalStatus.Rejected, "The proposal was read as rejected.", 1)]
    [InlineData(ConsoleProposalStatus.Expired, "The proposal was read as expired.", 1)]
    [InlineData(ConsoleProposalStatus.Cancelled, $"The proposal was read as cancelled. {CancelledAfterStart} {OfferedAgainAfter}", 0)]
    [InlineData(ConsoleProposalStatus.AwaitingApproval, "The proposal was read as awaiting approval. " + OfferedAgainAfter, 0)]
    [InlineData(ConsoleProposalStatus.Failed, "The proposal was read as failed. " + OfferedAgainAfter, 0)]
    public void Recovery_IsOfferedAgainOnlyAfterItsProposalNeverRan(ConsoleProposalStatus status, string state, int offers)
    {
        using var ctx = new BunitContext();
        ctx.Services.AddSingleton<IConsoleProposalsClient>(new FakeConsoleProposalsClient(details: [Proposal(status)]));

        var panel = Render(ctx, new() { Current = ScriptedFindingsClient.RecoveryFinding() }, new("op-1", ScriptedFindingsClient.Created()));

        Assert.Equal(state, panel.Find("[data-recovery-proposal-state]").TextContent);
        Assert.Equal(offers, panel.FindAll("[data-propose-recovery]").Count);
        Assert.EndsWith("/inbox?proposalId=prop-1", panel.Find("[data-recovery-proposal-link]").GetAttribute("href"), StringComparison.Ordinal);
    }

    [Fact]
    public void Recovery_IsNotOfferedAgainWhenItsProposalCannotBeRead()
    {
        using var ctx = new BunitContext();
        ctx.Services.AddSingleton<IConsoleProposalsClient>(new FakeConsoleProposalsClient());

        var panel = Render(ctx, new() { Current = ScriptedFindingsClient.RecoveryFinding() }, new("op-1", ScriptedFindingsClient.Created()));

        Assert.Equal(
            "The state of the proposal could not be read, so the recovery is not offered again here. Proposal not found.",
            panel.Find("[data-recovery-proposal-state]").TextContent);
        Assert.Empty(panel.FindAll("[data-propose-recovery]"));
    }

    [Theory]
    [InlineData("stalled")]
    [InlineData("broken")]
    public async Task RequestWithoutAnAnswer_IsNotShownAsStillWaiting(string answer)
    {
        using var ctx = new BunitContext();
        DeployRecoveryRequest? kept = null;
        var findings = new ScriptedFindingsClient
        {
            Current = ScriptedFindingsClient.RecoveryFinding(),
            Pending = answer == "stalled"
                ? new TaskCompletionSource<OperateSectionResult<OpsFindingProposeResponse>>().Task
                : Task.FromException<OperateSectionResult<OpsFindingProposeResponse>>(new IOException("The connection was closed.")),
        };
        var panel = Render(ctx, findings, request: null);
        panel.Render(p => p
            .Add(x => x.AnswerLimit, TimeSpan.FromMilliseconds(50))
            .Add(x => x.RequestChanged, request => kept = request));

        await panel.Find("[data-propose-recovery]").ClickAsync(new()).WaitAsync(TimeSpan.FromSeconds(5));
        panel.Render(p => p.Add(x => x.Request, kept));

        Assert.StartsWith(
            "The server gave no usable answer, so it is not known whether the request was carried out.",
            panel.Find("[data-recovery-message]").TextContent.Trim(),
            StringComparison.Ordinal);
        Assert.NotNull(panel.Find("[data-look-again]"));
    }

    private static IRenderedComponent<DeployRecoveryPanel> Render(
        BunitContext ctx, ScriptedFindingsClient findings, DeployRecoveryRequest? request)
    {
        ctx.Services.AddSingleton<IConsoleOpsFindingsClient>(findings);
        return ctx.Render<DeployRecoveryPanel>(p => p
            .Add(x => x.Operation, OperateDeployPageRenderTests.OperationOfRelease("ManualInterventionRequired") with { OperationId = "op-1", Kind = "Deploy" })
            .Add(x => x.Request, request));
    }

    private static ConsoleProposalDetail Proposal(ConsoleProposalStatus status) => new(
        "prop-1", ConsoleProposalKind.Unknown, status, null, null, "Deploy rev-1 again.", [], [], ConsoleProposalRisk.Unknown,
        [], [], null, null, null, null, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, null)
    {
        ResolutionReason = status == ConsoleProposalStatus.Cancelled ? CancelledAfterStart : null,
    };
}
