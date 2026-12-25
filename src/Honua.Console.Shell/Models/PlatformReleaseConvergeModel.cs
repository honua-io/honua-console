using Honua.Console.Contracts;

namespace Honua.Console.Shell.Models;

public sealed record PlatformReleaseConvergeTargetOutcomeView(string TargetId, OperateStatus Outcome)
{
    public string? ProposalId { get; init; }

    public string? OperationId { get; init; }

    public string? LastAppliedRevision { get; init; }
}

public sealed record PlatformReleaseConvergeView(IReadOnlyList<PlatformReleaseConvergeTargetOutcomeView> Targets);

public static class PlatformReleaseConvergeMapper
{
    private const string UnknownState = "unknown";

    public static PlatformReleaseConvergeView Map(PlatformReleaseConvergeResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);

        return new PlatformReleaseConvergeView(
            (response.Targets ?? []).Select(target => new PlatformReleaseConvergeTargetOutcomeView(target.TargetId, Outcome(target))
            {
                ProposalId = NullIfBlank(target.ProposalId),
                OperationId = NullIfBlank(target.OperationId),
                LastAppliedRevision = NullIfBlank(target.LastAppliedRevision),
            }).ToArray());
    }

    private static OperateStatus Outcome(PlatformReleaseConvergeTargetOutcome target)
    {
        var message = NullIfBlank(target.Message);
        if (NullIfBlank(target.Outcome) is not { } outcome)
        {
            return new OperateStatus(UnknownState, message ?? "The server reported no outcome.");
        }

        return KnownOutcome(outcome, target) is { } known
            ? known with { Description = message ?? known.Description }
            : new OperateStatus(UnknownState, $"Console does not know the outcome \"{outcome}\". {message}".TrimEnd());
    }

    private static OperateStatus? KnownOutcome(string outcome, PlatformReleaseConvergeTargetOutcome target) =>
        outcome.ToLowerInvariant() switch
        {
            "already-converged" => new("already converged", "Nothing was changed."),
            "skipped-pinned" => new("skipped", "The target is pinned to another artifact."),
            "blocked" => new("blocked", "The server gave no reason."),
            "operation-created" or "unknown-treated-divergent" => string.IsNullOrWhiteSpace(target.ProposalId)
                ? new("operation created", "An operation was created. This answer does not give its state.")
                : new("proposal created", "A proposal was created. It runs only after it is approved in Approvals."),
            _ => null,
        };

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
