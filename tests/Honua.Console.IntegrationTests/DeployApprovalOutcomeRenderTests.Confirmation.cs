using AngleSharp.Dom;
using Bunit;
using Bunit.Rendering;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.IntegrationTests;

public sealed partial class DeployApprovalOutcomeRenderTests
{
    [Fact]
    public async Task CancelledRollbackConfirmation_KeepsTheMessageOfAnUnansweredRequest()
    {
        using var ctx = new BunitContext();
        var panel = Render(ctx, new ScriptedApprovalClient(Operation()) { Rollback = () => Denied(Unanswered) });
        await ConfirmRollbackAsync(panel);

        await panel.Find(RollbackButton).ClickAsync(new());
        await panel.Find(".operate-deploy-confirm .console-button-secondary").ClickAsync(new());

        Assert.Equal($"{Unanswered} The last state that was read is: succeeded.", ActionMessage(panel));
    }

    [Fact]
    public async Task ReasonCannotBeTypedWhileTheConfirmationShowsTheOneThatIsSent()
    {
        using var ctx = new BunitContext();
        var panel = Render(ctx, new ScriptedApprovalClient(Operation()));

        await panel.Find(RollbackButton).ClickAsync(new());
        Assert.True(panel.Find("textarea").HasAttribute("disabled"));

        await panel.Find(".operate-deploy-confirm .console-button-secondary").ClickAsync(new());
        Assert.False(panel.Find("textarea").HasAttribute("disabled"));
    }

    [Fact]
    public async Task RollbackConfirmationWithoutAPlan_SaysThatTheEffectOnDataIsNotKnown()
    {
        using var ctx = new BunitContext();
        var plan = new DeployOperationRollbackSummary(GitOpsRollbackClassification.MetadataOnly, false, false, [], [], null);
        var withPlan = Render(ctx, new ScriptedApprovalClient(Operation() with { RollbackPlan = plan }));
        await withPlan.Find(RollbackButton).ClickAsync(new());
        Assert.Empty(withPlan.FindAll("[data-rollback-effect-unknown]"));
        using var other = new BunitContext();
        var withoutPlan = Render(other, new ScriptedApprovalClient(Operation()));

        await withoutPlan.Find(RollbackButton).ClickAsync(new());

        Assert.Equal(
            "The server reported no rollback plan, so the effect on data is not known.",
            Text(withoutPlan.Find("[data-rollback-effect-unknown]")));
    }

    [Theory]
    [InlineData(null, "Rollback requested.")]
    [InlineData("Refused by the server.", "Refused by the server. The last state that was read is: succeeded.")]
    public async Task Outcome_IsShownBeforeTheParentHasHandledTheState(string? refusal, string expected)
    {
        using var ctx = new BunitContext();
        var client = new ScriptedApprovalClient(Operation())
        {
            Rollback = () => refusal is null ? Allowed(In(DeployOperationLifecycle.RollbackRequested)) : Denied(refusal),
        };
        var panel = Render(ctx, client);
        var slowParent = new TaskCompletionSource();
        panel.Render(p => p.Add(x => x.OnStatusChanged, _ => slowParent.Task));

        var confirming = ConfirmRollbackAsync(panel);

        panel.WaitForAssertion(() => Assert.Equal(expected, ActionMessage(panel)), Wait);
        Assert.False(confirming.IsCompleted);
        slowParent.SetResult();
        await confirming;
        Assert.Equal(expected, ActionMessage(panel));
    }

    [Fact]
    public async Task RollbackConfirmationClosedByARead_SaysWhy()
    {
        using var ctx = new BunitContext();
        var client = new ScriptedApprovalClient(Operation());
        var panel = Render(ctx, client, TimeSpan.FromMilliseconds(20));
        await panel.Find(RollbackButton).ClickAsync(new());

        client.Current = Allowed(In(DeployOperationLifecycle.RolledBack));

        panel.WaitForAssertion(
            () => Assert.Equal(
                "The rollback confirmation was closed. The operation was read as rolled back, and Console offers no rollback from that state.",
                Text(panel.Find("[data-confirmation-closed]"))), Wait);
        Assert.Empty(panel.FindAll(".operate-deploy-confirm"));
    }

    [Fact]
    public async Task ReadAgain_IsNotOverwrittenByAPollThatStartedBefore()
    {
        using var ctx = new BunitContext();
        var client = new ScriptedApprovalClient(Operation());
        var panel = Render(ctx, client, TimeSpan.FromMilliseconds(20));
        client.Current = Denied("The server is not reachable.");
        panel.WaitForAssertion(() => Assert.NotNull(panel.Find("[data-read-operation]")), Wait);
        var earlierPoll = client.HoldNextRead();
        await earlierPoll.Started.Task.WaitAsync(Wait);
        client.Current = Allowed(In(DeployOperationLifecycle.RolledBack));

        await panel.Find("[data-read-operation]").ClickAsync(new());
        var shownLater = new List<DeployOperationLifecycle?>();
        panel.Render(p => p.Add(x => x.OnStatusChanged, state => shownLater.Add(state?.Lifecycle)));
        earlierPoll.Answer.SetResult(Allowed(Operation()));
        await Task.Delay(TimeSpan.FromMilliseconds(200));

        Assert.Empty(shownLater);
        Assert.Equal("rolled back", Text(panel.Find(".console-panel-heading .console-status")));
    }

    [Fact]
    public async Task OnlyADeployCanBeSubmitted()
    {
        var client = new InMemoryConsoleDeployApprovalClient(
            [In(DeployOperationLifecycle.AwaitingApproval) with { Kind = "Migration" }]);
        var review = await client.OpenSubmitReviewAsync("op-1");

        var result = await client.SubmitAsync(review.Value!, null);

        Assert.Equal("Only deploy workflow operations can be submitted.", result.Message);
    }

    [Fact]
    public async Task TwoQuickClicksOnApprove_SendOneRequest()
    {
        using var ctx = new BunitContext();
        var answering = new TaskCompletionSource();
        var client = new ScriptedApprovalClient(In(DeployOperationLifecycle.AwaitingApproval))
        {
            Submit = () => Allowed(In(DeployOperationLifecycle.Submitted)),
            Answering = answering.Task,
        };
        var panel = Render(ctx, client);
        await panel.Find(ApproveButton).ClickAsync(new());

        await ClickTwiceAsync(panel.Find(ApproveButton), answering);

        Assert.Equal((1, 1), (client.Reviews, client.Submits));
    }

    [Fact]
    public async Task TwoQuickClicksOnConfirmRollback_SendOneRequest()
    {
        using var ctx = new BunitContext();
        var answering = new TaskCompletionSource();
        var client = new ScriptedApprovalClient(Operation())
        {
            Rollback = () => Allowed(In(DeployOperationLifecycle.RollbackRequested)),
            Answering = answering.Task,
        };
        var panel = Render(ctx, client);
        await panel.Find(RollbackButton).ClickAsync(new());

        await ClickTwiceAsync(panel.Find(".console-button-danger"), answering);

        Assert.Equal(1, client.Rollbacks);
    }

    // The first click can take the button away, and then the second one has nothing to reach.
    private static async Task ClickTwiceAsync(IElement button, TaskCompletionSource answering)
    {
        var first = button.ClickAsync(new());
        var second = Record.ExceptionAsync(() => button.ClickAsync(new()));
        answering.SetResult();
        await first;
        var failure = await second;
        Assert.True(failure is null or ElementRemovedFromDomException or UnknownEventHandlerIdException, failure?.ToString());
    }
}
