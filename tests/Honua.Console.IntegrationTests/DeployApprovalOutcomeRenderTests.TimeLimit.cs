using Bunit;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;

namespace Honua.Console.IntegrationTests;

public sealed partial class DeployApprovalOutcomeRenderTests
{
    private static readonly TimeSpan ShortLimit = TimeSpan.FromMilliseconds(50);

    [Fact]
    public async Task RollbackWhoseAnswerStalls_FreesThePanel()
    {
        using var ctx = new BunitContext();
        var client = new ScriptedApprovalClient(Operation()) { Answering = new TaskCompletionSource().Task };
        var panel = Render(ctx, client);
        panel.Render(p => p.Add(x => x.AnswerLimit, ShortLimit));

        await ConfirmRollbackAsync(panel).WaitAsync(Wait);

        Assert.Equal($"{Unanswered} The last state that was read is: succeeded.", ActionMessage(panel));
        Assert.False(panel.Find(RollbackButton).HasAttribute("disabled"));
    }

    [Fact]
    public async Task PollThatStalls_IsShownAsAFailedRead()
    {
        using var ctx = new BunitContext();
        var client = new ScriptedApprovalClient(Operation());
        var panel = Render(ctx, client, TimeSpan.FromMilliseconds(20));
        panel.Render(p => p.Add(x => x.AnswerLimit, ShortLimit));
        client.Current = Denied("The server is not reachable.");
        panel.WaitForAssertion(() => Assert.NotNull(panel.Find("[data-operation-unread]")), Wait);
        client.Current = Allowed(Operation());
        panel.WaitForAssertion(() => Assert.Empty(panel.FindAll("[data-operation-unread]")), Wait);

        await client.HoldNextRead().Started.Task.WaitAsync(Wait);

        panel.WaitForAssertion(
            () => Assert.Contains(
                "The server did not answer in time, or its answer could not be read.",
                Text(panel.Find("[data-operation-unread]")),
                StringComparison.Ordinal),
            Wait);
    }

    [Fact]
    public async Task AnswerAboutAnotherOperation_IsNotUsed()
    {
        using var ctx = new BunitContext();
        var other = In(DeployOperationLifecycle.RollbackRequested) with { OperationId = "op-2" };
        var panel = Render(ctx, new ScriptedApprovalClient(Operation()) { Rollback = () => Allowed(other) });

        await ConfirmRollbackAsync(panel);

        Assert.Equal($"{Unanswered} The last state that was read is: succeeded.", ActionMessage(panel));
    }

    [Theory]
    [InlineData(DeployOperationLifecycle.RollbackRequested, 1)]
    [InlineData(DeployOperationLifecycle.Succeeded, 0)]
    public async Task UnansweredRequest_IsReportedToThePageWhenTheStateChanged(DeployOperationLifecycle readAfterwards, int reports)
    {
        using var ctx = new BunitContext();
        var client = new ScriptedApprovalClient(Operation());
        client.Rollback = () =>
        {
            client.Current = Allowed(In(readAfterwards));
            return Denied(Unanswered);
        };
        var panel = Render(ctx, client);
        var actioned = new List<DeployOperationLifecycle>();
        panel.Render(p => p.Add(x => x.OnActioned, operation => actioned.Add(operation.Lifecycle)));

        await ConfirmRollbackAsync(panel);

        Assert.Equal(Enumerable.Repeat(readAfterwards, reports), actioned);
    }
}
