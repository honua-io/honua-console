using Honua.Console.Contracts;
using Honua.Console.Shell.Services;

namespace Honua.Console.IntegrationTests;

internal sealed class ScriptedFindingsClient : IConsoleOpsFindingsClient
{
    public required OperateSectionResult<OpsFindingsListResponse> Current { get; set; }
    public OperateSectionResult<OpsFindingProposeResponse>? Proposed { get; init; }
    public Task<OperateSectionResult<OpsFindingProposeResponse>>? Pending { get; init; }

    public Task<OperateSectionResult<OpsFindingsListResponse>> ListAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(Current);

    public Task<OperateSectionResult<OpsFindingProposeResponse>> ProposeAsync(string findingId, CancellationToken cancellationToken = default) =>
        Pending ?? Task.FromResult(Proposed ?? throw new InvalidOperationException("No recovery was proposed by this scenario."));

    public static OperateSectionResult<OpsFindingProposeResponse> Created() =>
        OperateSectionResult<OpsFindingProposeResponse>.Allowed(new() { Status = "ProposalCreated", ProposalId = "prop-1" });

    public static OperateSectionResult<OpsFindingsListResponse> RecoveryFinding() =>
        OperateSectionResult<OpsFindingsListResponse>.Allowed(new()
        {
            Findings = [new() { Id = "finding-1", Subject = new() { OperationId = "op-1" }, RecommendedAction = new() { Summary = "Deploy rev-1 again." } }],
        });
}
