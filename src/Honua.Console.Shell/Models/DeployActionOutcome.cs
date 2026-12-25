using Honua.Console.Contracts;

namespace Honua.Console.Shell.Models;

public enum DeployAction
{
    Approval,
    Rollback,
}

public enum DeployAnswerKind
{
    Answered,
    Refused,
    Unanswered,
}

public sealed record DeployActionAnswer(DeployAction Action, DeployAnswerKind Kind, string Message)
{
    public static DeployActionAnswer Answered(DeployAction action) => new(action, DeployAnswerKind.Answered, string.Empty);
}

// Says what the answer was and which state was read last. It never says who caused that state: the server answers 200
// with the unchanged operation when it started nothing, and also when somebody else acted first.
public sealed record DeployActionOutcome(string Message, string CssClass)
{
    private const string Success = "console-state-success";
    private const string Warning = "console-state-warning";
    private const string Danger = "console-state-danger";
    private const string UnknownState = "Console does not know the state that the server reported.";

    public bool IsTakenUp => CssClass == Success;

    public static DeployActionOutcome Of(DeployActionAnswer answer, DeployOperationLifecycle state) => answer.Kind switch
    {
        DeployAnswerKind.Refused => new($"{ServerMessageText.AsSentence(answer.Message)} {LastRead(state)}", Danger),
        DeployAnswerKind.Unanswered => new($"{ServerMessageText.AsSentence(answer.Message)} {LastRead(state)}", Warning),
        _ => answer.Action == DeployAction.Rollback ? OfRollback(state) : OfApproval(state),
    };

    private static DeployActionOutcome OfApproval(DeployOperationLifecycle state) => state switch
    {
        DeployOperationLifecycle.Planned => new("The deployment was not started. It is planned.", Warning),
        DeployOperationLifecycle.AwaitingApproval => new("The deployment was not started. It is awaiting approval.", Warning),
        DeployOperationLifecycle.Submitted => new("The deployment is submitted.", Success),
        DeployOperationLifecycle.Reconciling => new("The deployment is reconciling.", Success),
        DeployOperationLifecycle.Succeeded => new("The deployment has succeeded.", Success),
        DeployOperationLifecycle.Failed => new("The deployment has failed.", Danger),
        DeployOperationLifecycle.RollbackRequested => new("A rollback of the deployment is requested.", Warning),
        DeployOperationLifecycle.RolledBack => new("The deployment is rolled back.", Warning),
        DeployOperationLifecycle.ManualInterventionRequired => new("The deployment needs manual intervention.", Danger),
        _ => new(UnknownState, Warning),
    };

    // A rollback that starts is recorded before anything else happens, so a state from before it means that none started.
    // Failed and ManualInterventionRequired are both the result of a rollback and states from before it.
    private static DeployActionOutcome OfRollback(DeployOperationLifecycle state) => state switch
    {
        DeployOperationLifecycle.Planned
            or DeployOperationLifecycle.AwaitingApproval
            or DeployOperationLifecycle.Submitted
            or DeployOperationLifecycle.Reconciling
            or DeployOperationLifecycle.Succeeded =>
            new($"No rollback was started. The operation is {DeployOperationPresentation.Label(state)}.", Danger),
        DeployOperationLifecycle.RollbackRequested => new("Rollback requested.", Success),
        DeployOperationLifecycle.RolledBack => new("The operation is rolled back.", Success),
        DeployOperationLifecycle.Failed =>
            new("The operation has failed. The answer does not say whether a rollback was tried.", Danger),
        DeployOperationLifecycle.ManualInterventionRequired =>
            new("The operation needs manual intervention. The answer does not say whether a rollback was tried.", Danger),
        _ => new(UnknownState, Warning),
    };

    private static string LastRead(DeployOperationLifecycle state) => state == DeployOperationLifecycle.Unknown
        ? UnknownState
        : $"The last state that was read is: {DeployOperationPresentation.Label(state)}.";
}
