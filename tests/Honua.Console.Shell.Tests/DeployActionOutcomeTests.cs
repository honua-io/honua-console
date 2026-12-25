using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Tests;

public sealed class DeployActionOutcomeTests
{
    private const string Success = "console-state-success";
    private const string Warning = "console-state-warning";
    private const string Danger = "console-state-danger";
    private const string UnknownState = "Console does not know the state that the server reported.";

    private static readonly Dictionary<DeployOperationLifecycle, (string Message, string CssClass)> AfterApproval = new()
    {
        [DeployOperationLifecycle.Unknown] = (UnknownState, Warning),
        [DeployOperationLifecycle.Planned] = ("The deployment was not started. It is planned.", Warning),
        [DeployOperationLifecycle.AwaitingApproval] = ("The deployment was not started. It is awaiting approval.", Warning),
        [DeployOperationLifecycle.Submitted] = ("The deployment is submitted.", Success),
        [DeployOperationLifecycle.Reconciling] = ("The deployment is reconciling.", Success),
        [DeployOperationLifecycle.Succeeded] = ("The deployment has succeeded.", Success),
        [DeployOperationLifecycle.Failed] = ("The deployment has failed.", Danger),
        [DeployOperationLifecycle.RollbackRequested] = ("A rollback of the deployment is requested.", Warning),
        [DeployOperationLifecycle.RolledBack] = ("The deployment is rolled back.", Warning),
        [DeployOperationLifecycle.ManualInterventionRequired] = ("The deployment needs manual intervention.", Danger),
    };

    private static readonly Dictionary<DeployOperationLifecycle, (string Message, string CssClass)> AfterRollback = new()
    {
        [DeployOperationLifecycle.Unknown] = (UnknownState, Warning),
        [DeployOperationLifecycle.Planned] = ("No rollback was started. The operation is planned.", Danger),
        [DeployOperationLifecycle.AwaitingApproval] = ("No rollback was started. The operation is awaiting approval.", Danger),
        [DeployOperationLifecycle.Submitted] = ("No rollback was started. The operation is submitted.", Danger),
        [DeployOperationLifecycle.Reconciling] = ("No rollback was started. The operation is reconciling.", Danger),
        [DeployOperationLifecycle.Succeeded] = ("No rollback was started. The operation is succeeded.", Danger),
        [DeployOperationLifecycle.Failed] = ("The operation has failed. The answer does not say whether a rollback was tried.", Danger),
        [DeployOperationLifecycle.RollbackRequested] = ("Rollback requested.", Success),
        [DeployOperationLifecycle.RolledBack] = ("The operation is rolled back.", Success),
        [DeployOperationLifecycle.ManualInterventionRequired] =
            ("The operation needs manual intervention. The answer does not say whether a rollback was tried.", Danger),
    };

    public static TheoryData<DeployOperationLifecycle> EveryState => new(Enum.GetValues<DeployOperationLifecycle>());

    [Theory]
    [MemberData(nameof(EveryState))]
    public void AnsweredApproval_SaysOnlyWhichStateWasReturned(DeployOperationLifecycle state) =>
        AssertOutcome(AfterApproval[state], DeployActionAnswer.Answered(DeployAction.Approval), state);

    [Theory]
    [MemberData(nameof(EveryState))]
    public void AnsweredRollback_SaysOnlyWhichStateWasReturned(DeployOperationLifecycle state) =>
        AssertOutcome(AfterRollback[state], DeployActionAnswer.Answered(DeployAction.Rollback), state);

    [Theory]
    [MemberData(nameof(EveryState))]
    public void RefusedOrUnansweredAction_AddsTheStateThatWasReadLast(DeployOperationLifecycle state)
    {
        var lastRead = state == DeployOperationLifecycle.Unknown
            ? UnknownState
            : $"The last state that was read is: {DeployOperationPresentation.Label(state)}.";
        foreach (var action in Enum.GetValues<DeployAction>())
        {
            AssertOutcome(($"No. {lastRead}", Danger), new(action, DeployAnswerKind.Refused, "No."), state);
            AssertOutcome(($"Lost. {lastRead}", Warning), new(action, DeployAnswerKind.Unanswered, "Lost."), state);
        }
    }

    [Theory]
    [InlineData("The target is busy", "The target is busy.")]
    [InlineData("The target is busy. ", "The target is busy.")]
    [InlineData("Is the target busy?", "Is the target busy?")]
    [InlineData("The target is busy…", "The target is busy…")]
    [InlineData("対象は使用中です。", "対象は使用中です。")]
    [InlineData("هل الهدف مشغول؟", "هل الهدف مشغول؟")]
    [InlineData("लक्ष्य व्यस्त है।", "लक्ष्य व्यस्त है।")]
    [InlineData("The target said \"busy.\"", "The target said \"busy.\"")]
    [InlineData("It is busy (try later.)", "It is busy (try later.)")]
    [InlineData("It is busy (deploy)", "It is busy (deploy).")]
    public void ReasonOfTheServer_DoesNotRunIntoTheNextSentence(string reason, string expected) =>
        AssertOutcome(
            ($"{expected} The last state that was read is: succeeded.", Danger),
            new(DeployAction.Rollback, DeployAnswerKind.Refused, reason),
            DeployOperationLifecycle.Succeeded);

    [Fact]
    public void OnlyAStateThatShowsTheActionCountsAsTakenUp()
    {
        Assert.Equal(
            [DeployOperationLifecycle.Submitted, DeployOperationLifecycle.Reconciling, DeployOperationLifecycle.Succeeded],
            TakenUp(DeployAction.Approval));
        Assert.Equal(
            [DeployOperationLifecycle.RollbackRequested, DeployOperationLifecycle.RolledBack],
            TakenUp(DeployAction.Rollback));
    }

    private static IEnumerable<DeployOperationLifecycle> TakenUp(DeployAction action) =>
        Enum.GetValues<DeployOperationLifecycle>().Where(state => DeployActionOutcome.Of(DeployActionAnswer.Answered(action), state).IsTakenUp);

    private static void AssertOutcome((string Message, string CssClass) expected, DeployActionAnswer answer, DeployOperationLifecycle state) =>
        Assert.Equal(new DeployActionOutcome(expected.Message, expected.CssClass), DeployActionOutcome.Of(answer, state));
}
