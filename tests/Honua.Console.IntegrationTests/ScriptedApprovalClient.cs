using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.IntegrationTests;

internal sealed record HeldRead(TaskCompletionSource Started, TaskCompletionSource<OperateSectionResult<DeployOperationProposal>> Answer);

internal sealed class ScriptedApprovalClient(DeployOperationProposal operation) : IConsoleDeployApprovalClient
{
    private HeldRead? _held;

    public OperateSectionResult<DeployOperationProposal> Current { get; set; } =
        OperateSectionResult<DeployOperationProposal>.Allowed(operation);
    public Func<OperateSectionResult<DeployOperationProposal>>? Rollback { get; set; }
    public Func<OperateSectionResult<DeployOperationProposal>>? Submit { get; init; }
    public int Reads { get; private set; }
    public int Rollbacks { get; private set; }
    public (string, string?) Sent { get; private set; }

    public Task<OperateSectionResult<DeployOperationProposal>> GetOperationAsync(string operationId, CancellationToken cancellationToken = default)
    {
        Reads++;
        if (Interlocked.Exchange(ref _held, null) is not { } held) return Task.FromResult(Current);
        held.Started.SetResult();
        return held.Answer.Task;
    }

    public HeldRead HoldNextRead()
    {
        var held = new HeldRead(
            new(TaskCreationOptions.RunContinuationsAsynchronously), new(TaskCreationOptions.RunContinuationsAsynchronously));
        _held = held;
        return held;
    }

    public Task<OperateSectionResult<DeployOperationProposal>> RollbackAsync(string operationId, string? reason, CancellationToken cancellationToken = default)
    {
        Rollbacks++;
        Sent = (operationId, reason);
        return Task.FromResult(Rollback!());
    }

    public Task<OperateSectionResult<ConsoleDeployApprovalReview>> OpenSubmitReviewAsync(string operationId, CancellationToken cancellationToken = default) =>
        new InMemoryConsoleDeployApprovalClient([Current.Value!]).OpenSubmitReviewAsync(operationId, cancellationToken);

    public Task<OperateSectionResult<DeployOperationProposal>> SubmitAsync(ConsoleDeployApprovalReview review, string? reason, CancellationToken cancellationToken = default) =>
        Task.FromResult(Submit!());

    public Task<OperateSectionResult<IReadOnlyList<DeployOperationProposal>>> ListPendingAsync(IReadOnlyList<string> operationIds, CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException("No list was requested by this scenario.");
}
