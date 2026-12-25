using Bunit;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed partial class DeployApprovalOutcomeRenderTests
{
    private const string Unanswered = "The server gave no usable answer, so it is not known whether the request was carried out.";
    private const string RollbackButton = "button.operate-deploy-rollback-button";
    private const string ApproveButton = ".operate-deploy-action-row button.console-button:not(.console-button-secondary)";
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task UnansweredRollback_ShowsTheStateReadAfterIt_AndOffersNoSecondRollback()
    {
        using var ctx = new BunitContext();
        var client = new ScriptedApprovalClient(Operation());
        client.Rollback = () =>
        {
            client.Current = Allowed(In(DeployOperationLifecycle.RollbackRequested));
            return Denied(Unanswered);
        };
        var panel = Render(ctx, client);

        await ConfirmRollbackAsync(panel);

        Assert.Equal($"{Unanswered} The last state that was read is: rollback requested.", ActionMessage(panel));
        Assert.Empty(panel.FindAll(RollbackButton));
        Assert.Equal(1, client.Rollbacks);
    }

    [Fact]
    public async Task UnansweredRollback_WithoutAReadableState_TurnsTheActionsOffUntilItIsRead()
    {
        using var ctx = new BunitContext();
        var client = new ScriptedApprovalClient(Operation());
        client.Rollback = () =>
        {
            client.Current = Denied("The server is not reachable.");
            return Denied(Unanswered);
        };
        var panel = Render(ctx, client);

        await ConfirmRollbackAsync(panel);

        Assert.Equal($"{Unanswered} The last state that was read is: succeeded.", ActionMessage(panel));
        Assert.True(panel.Find(RollbackButton).HasAttribute("disabled"));
        Assert.StartsWith(
            "The current state could not be read, so this shows the last state that was read and the actions are off. The server is not reachable.",
            Text(panel.Find("[data-operation-unread]")), StringComparison.Ordinal);

        client.Current = Allowed(Operation());
        await panel.Find("[data-read-operation]").ClickAsync(new());

        Assert.Empty(panel.FindAll("[data-operation-unread]"));
        Assert.Equal($"{Unanswered} The last state that was read is: succeeded.", ActionMessage(panel));
        Assert.False(panel.Find(RollbackButton).HasAttribute("disabled"));
    }

    [Fact]
    public async Task UnansweredRollback_ShowsEveryLaterStateThatIsRead()
    {
        using var ctx = new BunitContext();
        var client = new ScriptedApprovalClient(Operation()) { Rollback = () => Denied(Unanswered) };
        var panel = Render(ctx, client, TimeSpan.FromMilliseconds(20));
        await ConfirmRollbackAsync(panel);

        client.Current = Allowed(In(DeployOperationLifecycle.RolledBack));

        panel.WaitForAssertion(
            () => Assert.Equal($"{Unanswered} The last state that was read is: rolled back.", ActionMessage(panel)), Wait);
    }

    [Theory]
    [InlineData(DeployOperationLifecycle.Succeeded, "bad release")]
    [InlineData(DeployOperationLifecycle.RollbackRequested, null)]
    public async Task TypedReason_IsKeptUnlessTheRollbackWasTakenUp(DeployOperationLifecycle returned, string? expected)
    {
        using var ctx = new BunitContext();
        var panel = Render(ctx, new ScriptedApprovalClient(Operation()) { Rollback = () => Allowed(In(returned)) });
        panel.Find("textarea").Change("bad release");

        await ConfirmRollbackAsync(panel);

        Assert.Equal(expected, panel.Find("textarea").GetAttribute("value"));
    }

    [Fact]
    public async Task ApprovalThatStartedNothing_KeepsTheTypedReason()
    {
        using var ctx = new BunitContext();
        var waiting = In(DeployOperationLifecycle.AwaitingApproval);
        var panel = Render(ctx, new ScriptedApprovalClient(waiting) { Submit = () => Allowed(waiting) });
        panel.Find("textarea").Change("reviewed");

        await ApproveAsync(panel);

        Assert.Equal("The deployment was not started. It is awaiting approval.", ActionMessage(panel));
        Assert.Equal("reviewed", panel.Find("textarea").GetAttribute("value"));
    }

    [Fact]
    public async Task ApprovalAfterAnotherPersonApproved_SaysOnlyThatItIsSubmitted()
    {
        using var ctx = new BunitContext();
        var client = new InMemoryConsoleDeployApprovalClient([In(DeployOperationLifecycle.AwaitingApproval)]);
        var panel = Render(ctx, client);
        await panel.Find(ApproveButton).ClickAsync(new());
        var otherReview = await client.OpenSubmitReviewAsync("op-1");
        await client.SubmitAsync(otherReview.Value!, "approved by another person");

        await panel.Find(ApproveButton).ClickAsync(new());

        Assert.Equal("The deployment is submitted.", ActionMessage(panel));
    }

    [Fact]
    public void WaitingOperationThatIsNotADeployment_IsNotOfferedForApproval()
    {
        using var ctx = new BunitContext();
        var gate = In(DeployOperationLifecycle.AwaitingApproval) with { Kind = "CoordinatedRelease" };

        var panel = Render(ctx, new ScriptedApprovalClient(gate));

        Assert.Empty(panel.FindAll(ApproveButton));
        Assert.Equal("Console has no control to approve or decline this kind of operation.", Text(panel.Find("[data-no-reject-note]")));
    }

    [Fact]
    public async Task RollbackThatTheServerReturnsUnchanged_IsNotCalledRequested()
    {
        using var ctx = new BunitContext();
        var client = new ScriptedApprovalClient(Operation()) { Rollback = () => Allowed(Operation()) };
        var panel = Render(ctx, client);

        await ConfirmRollbackAsync(panel);

        Assert.Equal("No rollback was started. The operation is succeeded.", ActionMessage(panel));
    }

    [Fact]
    public async Task RollbackConfirmation_ShowsAndSendsWhatWasThereWhenItOpened()
    {
        using var ctx = new BunitContext();
        var client = new ScriptedApprovalClient(Operation()) { Rollback = () => Allowed(In(DeployOperationLifecycle.RollbackRequested)) };
        var panel = Render(ctx, client);
        panel.Find("textarea").Change("bad release");
        await panel.Find(RollbackButton).ClickAsync(new());

        Assert.Equal(["op-1", "roads", "prod", "rev-2", "bad release"],
            panel.FindAll("[data-rollback-request] dd").Select(Text));
        panel.Find("textarea").Change("edited later");
        await panel.Find(".console-button-danger").ClickAsync(new());

        Assert.Equal(("op-1", "bad release"), client.Sent);
    }

    [Fact]
    public async Task PollingGoesOnAfterADeployFinished_AndShowsTheEndOfItsRollback()
    {
        using var ctx = new BunitContext();
        var client = new ScriptedApprovalClient(Operation());
        client.Rollback = () => client.Current = Allowed(In(DeployOperationLifecycle.RollbackRequested));
        var panel = Render(ctx, client, TimeSpan.FromMilliseconds(20));
        panel.WaitForAssertion(() => Assert.True(client.Reads > 2), Wait);
        await ConfirmRollbackAsync(panel);
        Assert.Equal("Rollback requested.", ActionMessage(panel));

        client.Current = Allowed(In(DeployOperationLifecycle.RolledBack));

        panel.WaitForAssertion(() => Assert.Equal("rolled back", Text(panel.Find(".console-panel-heading .console-status"))), Wait);
        Assert.Empty(panel.FindAll(".operate-deploy-action-message"));
    }

    [Fact]
    public void FailedPoll_KeepsTheOperationAndTheTypedReason()
    {
        using var ctx = new BunitContext();
        var client = new ScriptedApprovalClient(Operation());
        var panel = Render(ctx, client, TimeSpan.FromMilliseconds(20));
        panel.Find("textarea").Change("typed");

        client.Current = Denied("The server is not reachable.");

        panel.WaitForAssertion(() => Assert.NotNull(panel.Find("[data-operation-unread]")), Wait);
        Assert.Equal("typed", panel.Find("textarea").GetAttribute("value"));
    }

    [Fact]
    public void PhaseAndErrorOfAFailedOperation_AreShown()
    {
        using var ctx = new BunitContext();
        var failed = In(DeployOperationLifecycle.Failed) with { CurrentPhase = "admission", ErrorMessage = "No deploy backend is registered." };

        var panel = Render(ctx, new ScriptedApprovalClient(failed));

        Assert.Equal("admission", Text(panel.Find("[data-operation-phase]")));
        Assert.Equal("No deploy backend is registered.", Text(panel.Find("[data-operation-error]")));
    }

    private static async Task ApproveAsync(IRenderedComponent<OperateDeploymentApprovalPanel> panel)
    {
        await panel.Find(ApproveButton).ClickAsync(new());
        await panel.Find(ApproveButton).ClickAsync(new());
    }

    private static IRenderedComponent<OperateDeploymentApprovalPanel> Render(
        BunitContext ctx, IConsoleDeployApprovalClient client, TimeSpan? pollInterval = null)
    {
        ctx.JSInterop.SetupModule(ConsoleOverlayFocusTrap.ModulePath).Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton<IConsoleDeployApprovalClient>(client);
        return ctx.Render<OperateDeploymentApprovalPanel>(p => p
            .Add(x => x.OperationId, "op-1")
            .Add(x => x.PollInterval, pollInterval));
    }

    private static async Task ConfirmRollbackAsync(IRenderedComponent<OperateDeploymentApprovalPanel> panel)
    {
        await panel.Find(RollbackButton).ClickAsync(new());
        await panel.Find(".console-button-danger").ClickAsync(new());
    }

    private static string ActionMessage(IRenderedComponent<OperateDeploymentApprovalPanel> panel) =>
        Text(panel.Find(".operate-deploy-action-message"));

    private static string Text(AngleSharp.Dom.IElement element) => string.Join(' ', element.ChildNodes
        .Where(node => node.NodeName != "BUTTON")
        .SelectMany(node => node.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));

    private static OperateSectionResult<DeployOperationProposal> Allowed(DeployOperationProposal operation) =>
        OperateSectionResult<DeployOperationProposal>.Allowed(operation);

    private static OperateSectionResult<DeployOperationProposal> Denied(string message) =>
        OperateSectionResult<DeployOperationProposal>.Denied(OperateSectionStatus.Unavailable, message);

    private static DeployOperationProposal In(DeployOperationLifecycle lifecycle) =>
        Operation() with { Lifecycle = lifecycle, RawStatus = lifecycle.ToString() };

    private static DeployOperationProposal Operation() => new(
        "op-1", DeployOperationLifecycle.Succeeded, "Succeeded", "Deploy", "normal", "roads", "prod", "rev-2", "rev-1", "deploy",
        "Deploy roads", null, null, null, null, [], null, [], [], DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch);
}
