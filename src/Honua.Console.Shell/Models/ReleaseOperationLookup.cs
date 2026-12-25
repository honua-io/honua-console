using Honua.Console.Shell.Services;

namespace Honua.Console.Shell.Models;

// The operations of the releases that are worth reading, and a text for the ones that may be missing.
public sealed record ReleaseOperationLookup(IReadOnlyList<string> OperationIds, string? Gap)
{
    public static ReleaseOperationLookup None { get; } = new([], null);

    public static ReleaseOperationLookup Of(
        OperateSectionResult<IReadOnlyList<GitOpsReleaseProposal>> releases,
        IReadOnlyList<OperateSectionResult<GitOpsReleaseDetail>> details)
    {
        if (!releases.IsAllowed)
        {
            return releases.Status == OperateSectionStatus.Unsupported
                ? None
                : new([], GitOpsReleasePresentation.OperationsMayBeMissing);
        }

        var gaps = new[]
        {
            details.Any(GitOpsReleasePresentation.IsOperationUnread) ? GitOpsReleasePresentation.OperationsMayBeMissing : null,
            releases.PartialResult ? $"{releases.Message} Operations of other releases are not shown here." : null,
        };
        return new(
            details.SelectMany(OpenOperationIds).Distinct(StringComparer.Ordinal).ToArray(),
            JoinTexts(gaps));
    }

    // An operation that was found before is still looked up when this lookup is not complete.
    public ReleaseOperationLookup After(ReleaseOperationLookup previous) => Gap is null
        ? this
        : this with { OperationIds = OperationIds.Union(previous.OperationIds, StringComparer.Ordinal).ToArray() };

    public OperateSectionResult<IReadOnlyList<DeployOperationProposal>> Listed(
        IReadOnlyList<DeployOperationProposal> operations,
        OperateSectionResult<IReadOnlyList<DeployOperationProposal>> read) =>
        OperateSectionResult<IReadOnlyList<DeployOperationProposal>>.Allowed(
            operations,
            read.PartialResult || Gap is not null,
            JoinTexts([Gap, read.Message]) ?? string.Empty);

    // The state of the release operation came with the release, so a finished one is not read again.
    private static IEnumerable<string> OpenOperationIds(OperateSectionResult<GitOpsReleaseDetail> read)
    {
        if (read is not { IsAllowed: true, Value.Operation: { } operation })
        {
            yield break;
        }

        if (!DeployOperationPresentation.IsTerminal(DeployOperationPresentation.MapLifecycle(operation.Status)))
        {
            yield return operation.OperationId;
        }

        if (!string.IsNullOrWhiteSpace(operation.DeployOperationId))
        {
            yield return operation.DeployOperationId;
        }
    }

    private static string? JoinTexts(IEnumerable<string?> texts)
    {
        var joined = string.Join(' ', texts.Where(text => !string.IsNullOrWhiteSpace(text)));
        return joined.Length == 0 ? null : joined;
    }
}
