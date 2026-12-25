using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.IntegrationTests;

internal sealed record HeldRead(TaskCompletionSource Started, TaskCompletionSource<OperateSectionResult<DeployOperationProposal>> Answer);

internal sealed class ScriptedApprovalClient(DeployOperationProposal operation) : IConsoleDeployApprovalClient
{
    private HeldRead? _held;
    private HeldRead? _everyLaterRead;

    public OperateSectionResult<DeployOperationProposal> Current { get; set; } =
        OperateSectionResult<DeployOperationProposal>.Allowed(operation);
    public Func<OperateSectionResult<DeployOperationProposal>>? Rollback { get; set; }
    public Func<OperateSectionResult<DeployOperationProposal>>? Submit { get; init; }
    public int Reads { get; private set; }
    public int Rollbacks { get; private set; }
    public int Submits { get; private set; }
    public int Reviews { get; private set; }
    public Task Answering { get; init; } = Task.CompletedTask;
    public (string, string?) Sent { get; private set; }

    public Task<OperateSectionResult<DeployOperationProposal>> GetOperationAsync(string operationId, CancellationToken cancellationToken = default)
    {
        Reads++;
        if (_everyLaterRead is { } stalled)
        {
            stalled.Started.TrySetResult();
            return stalled.Answer.Task;
        }

        if (Interlocked.Exchange(ref _held, null) is not { } held) return Task.FromResult(Current);
        held.Started.SetResult();
        return held.Answer.Task;
    }

    public HeldRead HoldNextRead() => _held = NewHeldRead();

    public HeldRead HoldReads() => _everyLaterRead = NewHeldRead();

    private static HeldRead NewHeldRead() => new(
        new(TaskCreationOptions.RunContinuationsAsynchronously), new(TaskCreationOptions.RunContinuationsAsynchronously));

    public async Task<OperateSectionResult<DeployOperationProposal>> RollbackAsync(string operationId, string? reason, CancellationToken cancellationToken = default)
    {
        Rollbacks++;
        Sent = (operationId, reason);
        await Answering;
        return Rollback!();
    }

    public Task<OperateSectionResult<ConsoleDeployApprovalReview>> OpenSubmitReviewAsync(string operationId, CancellationToken cancellationToken = default)
    {
        Reviews++;
        return new InMemoryConsoleDeployApprovalClient([Current.Value!]).OpenSubmitReviewAsync(operationId, cancellationToken);
    }

    public async Task<OperateSectionResult<DeployOperationProposal>> SubmitAsync(ConsoleDeployApprovalReview review, string? reason, CancellationToken cancellationToken = default)
    {
        Submits++;
        await Answering;
        return Submit!();
    }

    public Task<OperateSectionResult<IReadOnlyList<DeployOperationProposal>>> ListPendingAsync(IReadOnlyList<string> operationIds, CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException("No list was requested by this scenario.");
}
