using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.IntegrationTests;

internal sealed record HeldRead(TaskCompletionSource Started, TaskCompletionSource<OperateSectionResult<DeployOperationProposal>> Answer);

internal sealed class ScriptedApprovalClient(DeployOperationProposal operation) : IConsoleDeployApprovalClient
{
    private HeldRead? _held;

    public OperateSectionResult<DeployOperationProposal> Current { get; set; } =
        OperateSectionResult<DeployOperationProposal>.Allowed(operation);

    public Task<OperateSectionResult<DeployOperationProposal>> GetOperationAsync(string operationId, CancellationToken cancellationToken = default)
    {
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

    public Task<OperateSectionResult<DeployOperationProposal>> RollbackAsync(string operationId, string? reason, CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException("No rollback was requested by this scenario.");

    public Task<OperateSectionResult<ConsoleDeployApprovalReview>> OpenSubmitReviewAsync(string operationId, CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException("No review was opened by this scenario.");

    public Task<OperateSectionResult<DeployOperationProposal>> SubmitAsync(ConsoleDeployApprovalReview review, string? reason, CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException("No operation was submitted by this scenario.");

    public Task<OperateSectionResult<IReadOnlyList<DeployOperationProposal>>> ListPendingAsync(IReadOnlyList<string> operationIds, CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException("No list was requested by this scenario.");
}
