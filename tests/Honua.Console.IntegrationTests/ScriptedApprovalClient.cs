using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.IntegrationTests;

internal sealed class ScriptedApprovalClient(DeployOperationProposal operation) : IConsoleDeployApprovalClient
{
    public OperateSectionResult<DeployOperationProposal> Current { get; set; } =
        OperateSectionResult<DeployOperationProposal>.Allowed(operation);

    public Task<OperateSectionResult<DeployOperationProposal>> GetOperationAsync(string operationId, CancellationToken cancellationToken = default) =>
        Task.FromResult(Current);

    public Task<OperateSectionResult<DeployOperationProposal>> RollbackAsync(string operationId, string? reason, CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException("No rollback was requested by this scenario.");

    public Task<OperateSectionResult<ConsoleDeployApprovalReview>> OpenSubmitReviewAsync(string operationId, CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException("No review was opened by this scenario.");

    public Task<OperateSectionResult<DeployOperationProposal>> SubmitAsync(ConsoleDeployApprovalReview review, string? reason, CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException("No operation was submitted by this scenario.");

    public Task<OperateSectionResult<IReadOnlyList<DeployOperationProposal>>> ListPendingAsync(IReadOnlyList<string> operationIds, CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException("No list was requested by this scenario.");
}
