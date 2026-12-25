using System.Globalization;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

public sealed class HonuaServerPublishingWorkspaceDataSource : IPublishingWorkspaceDataSource
{
    private const string Surface = "Publishing";
    private const string ListContract = "GET /api/v1/console/publications";
    private const string GetContract = "GET /api/v1/console/publications/{publicationId}";
    private const string GetVersionContract = "GET /api/v1/console/publications/{publicationId}/versions/{versionSelector}";
    private const string RepublishContract = "POST /api/v1/console/publications/{publicationId}/republish";
    private const string RollbackContract = "POST /api/v1/console/publications/{publicationId}/rollback";
    private const int ListPageSize = 100;
    private const int MaxListPages = 100;

    private readonly IHonuaContentPublicationClient _client;
    private readonly IReadOnlyList<string> _publicationIds;

    public HonuaServerPublishingWorkspaceDataSource(
        IHonuaContentPublicationClient client,
        PublishingWorkspaceOptions options)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        ArgumentNullException.ThrowIfNull(options);
        _publicationIds = options.PublicationIds;
    }

    public async Task<PublishingWorkspace> GetWorkspaceAsync(CancellationToken cancellationToken = default)
    {
        // Explicit selections retain their per-item authorization/error behavior,
        // including against servers that predate collection discovery.
        if (_publicationIds.Count > 0)
        {
            var selectedMatrix = new List<PublishingMatrixRow>();
            var selectedReviews = new List<PublishingReview>();
            var states = new List<OperateCapabilityState>();
            foreach (var publicationId in _publicationIds)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var result = await _client.GetAsync(publicationId, cancellationToken).ConfigureAwait(false);
                if (result.Issue is { } selectedIssue)
                {
                    states.Add(ToCapabilityState(GetContract, selectedIssue, publicationId));
                    continue;
                }

                selectedMatrix.Add(PublishingWorkspaceMapper.ToMatrixRow(result.Data!));
                selectedReviews.Add(PublishingWorkspaceMapper.ToReview(result.Data!));
            }

            return new PublishingWorkspace(selectedMatrix, selectedReviews, states);
        }

        var listed = await ListAllAsync(cancellationToken).ConfigureAwait(false);
        if (listed.Issue is { } issue)
        {
            return new PublishingWorkspace(
                Matrix: [],
                Reviews: [],
                CapabilityStates: [ToListCapabilityState(issue)]);
        }

        var details = listed.Items;
        var matrix = new List<PublishingMatrixRow>(details.Count);
        var reviews = new List<PublishingReview>(details.Count);
        foreach (var detail in details)
        {
            matrix.Add(PublishingWorkspaceMapper.ToMatrixRow(detail));
            reviews.Add(PublishingWorkspaceMapper.ToReview(detail));
        }

        return new PublishingWorkspace(matrix, reviews, []);
    }

    private async Task<(IReadOnlyList<HonuaContentPublicationDetail> Items, HonuaAdminEndpointIssue? Issue)> ListAllAsync(
        CancellationToken cancellationToken)
    {
        var items = new List<HonuaContentPublicationDetail>();
        var seenCursors = new HashSet<string>(StringComparer.Ordinal);
        var seenPublications = new HashSet<string>(StringComparer.Ordinal);
        string? cursor = null;
        for (var page = 0; page < MaxListPages; page++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var result = await _client.ListAsync(cursor, ListPageSize, lifecycle: null, cancellationToken).ConfigureAwait(false);
            if (result.Issue is { } issue)
            {
                return ([], issue);
            }

            var payload = result.Data;
            if (payload?.Items is null)
            {
                return ([], new HonuaAdminEndpointIssue("Unavailable", ListContract, "The publication list returned an invalid page."));
            }

            if (payload.Items is { Count: > 0 } pageItems)
            {
                foreach (var item in pageItems)
                {
                    if (string.IsNullOrEmpty(item?.Route?.PublicationId))
                    {
                        return ([], new HonuaAdminEndpointIssue("Unavailable", ListContract, "The publication list returned an invalid item."));
                    }

                    if (seenPublications.Add(item.Route.PublicationId))
                    {
                        items.Add(item);
                    }
                }
            }

            var next = payload?.NextCursor;
            if (string.IsNullOrEmpty(next))
            {
                return (items, null);
            }

            if (!seenCursors.Add(next))
            {
                return ([], IncompletePagination("The publication list repeated a pagination cursor; reload to retry."));
            }

            cursor = next;
        }

        return ([], IncompletePagination("The publication list exceeded the page limit; select specific publication IDs and retry."));
    }

    private static HonuaAdminEndpointIssue IncompletePagination(string detail) =>
        new("Incomplete pagination", ListContract, detail);

    public async Task<PublishingLookupResult> LookupAsync(
        string publicationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(publicationId);

        var result = await _client.GetAsync(publicationId, cancellationToken).ConfigureAwait(false);
        return result.Issue is { } issue
            ? PublishingLookupResult.FromCapabilityState(ToCapabilityState(GetContract, issue, publicationId))
            : ToLookupResult(result.Data!);
    }

    public async Task<PublishingLookupResult> RepublishAsync(
        string publicationId,
        PublishingRepublishCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(publicationId);
        ArgumentNullException.ThrowIfNull(command);

        var (kept, refusal) = await KeepLiveVersionAsync(publicationId, cancellationToken).ConfigureAwait(false);
        if (kept is null)
        {
            return refusal!;
        }

        var request = kept with
        {
            Title = command.Title ?? kept.Title,
            ExpectedEtag = command.ExpectedEtag ?? kept.ExpectedEtag
        };

        var result = await _client.RepublishAsync(publicationId, request, cancellationToken).ConfigureAwait(false);
        return result.FindIssue(RepublishContract) is { } issue
            ? await ExplainAsync(new(_client, publicationId, request.ExpectedEtag), issue, cancellationToken).ConfigureAwait(false)
            : ToLookupResult(result.Data!);
    }

    private async Task<(HonuaRepublishContentRequest? Kept, PublishingLookupResult? Refusal)> KeepLiveVersionAsync(
        string publicationId,
        CancellationToken cancellationToken)
    {
        var current = await _client.GetAsync(publicationId, cancellationToken).ConfigureAwait(false);
        if (current.Issue is { } readIssue)
        {
            return (null, NothingRepublished(GetContract, readIssue, publicationId));
        }

        if (current.Data?.Route is not { ActiveVersionId.Length: > 0 } route)
        {
            var unnamed = new HonuaAdminEndpointIssue("Unavailable", GetContract, "The server did not name the live version.");
            return (null, NothingRepublished(GetContract, unnamed, publicationId));
        }

        // The detail lists only the newest versions, so after a rollback the live one can be missing from it.
        var active = await _client.GetVersionAsync(publicationId, route.ActiveVersionId, cancellationToken).ConfigureAwait(false);
        return active.Issue is { } versionIssue
            ? (null, NothingRepublished(GetVersionContract, versionIssue, publicationId))
            : (HonuaRepublishContentRequest.KeepingEverythingFrom(active.Data!) with { ExpectedEtag = route.Etag }, null);
    }

    public async Task<PublishingLookupResult> RollbackAsync(
        string publicationId,
        PublishingRollbackCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(publicationId);
        ArgumentNullException.ThrowIfNull(command);

        if (string.IsNullOrWhiteSpace(command.TargetVersionId) && command.TargetRevision is null)
        {
            return PublishingLookupResult.FromCapabilityState(new OperateCapabilityState(
                Surface,
                "Rejected",
                RollbackContract,
                "A rollback requires a target version id or target revision."));
        }

        var request = new HonuaRollbackContentRequest
        {
            TargetVersionId = command.TargetVersionId,
            TargetRevision = command.TargetRevision,
            ExpectedEtag = command.ExpectedEtag
        };

        var result = await _client.RollbackAsync(publicationId, request, cancellationToken).ConfigureAwait(false);
        return result.FindIssue(RollbackContract) is { } issue
            ? await ExplainAsync(new(_client, publicationId, request.ExpectedEtag), issue, cancellationToken).ConfigureAwait(false)
            : ToLookupResult(result.Data!);
    }

    private static async Task<PublishingLookupResult> ExplainAsync(
        PublicationConflict conflict,
        HonuaAdminEndpointIssue issue,
        CancellationToken cancellationToken)
    {
        if (issue.LeavesChangeOpen)
        {
            return new(null, [], []) { UnconfirmedReason = UnconfirmedPublicationChange.ReasonFrom(issue) };
        }

        var (explained, _) = await conflict.ExplainAsync(issue, cancellationToken).ConfigureAwait(false);
        return PublishingLookupResult.FromCapabilityState(ToCapabilityState(issue.Contract, explained, conflict.PublicationId));
    }

    private static PublishingLookupResult NothingRepublished(
        string contract,
        HonuaAdminEndpointIssue issue,
        string publicationId) =>
        PublishingLookupResult.FromCapabilityState(ToCapabilityState(
            contract,
            issue with { Detail = $"The live version could not be read, so nothing was republished. {issue.Detail}" },
            publicationId));

    private static PublishingLookupResult ToLookupResult(HonuaContentPublicationDetail detail) =>
        new(
            PublishingWorkspaceMapper.ToReview(detail),
            PublishingWorkspaceMapper.ToVersions(detail),
            [])
        { LiveRevision = detail.Route?.ActiveRevision ?? 0 };

    private static OperateCapabilityState ToListCapabilityState(HonuaAdminEndpointIssue issue)
    {
        var detail = issue.StatusCode is null
            ? issue.Detail
            : $"{issue.Detail} HTTP {issue.StatusCode.Value.ToString(CultureInfo.InvariantCulture)}.";

        return new OperateCapabilityState(
            Surface,
            issue.State,
            issue.Contract ?? ListContract,
            detail);
    }

    private static OperateCapabilityState ToCapabilityState(
        string contract,
        HonuaAdminEndpointIssue issue,
        string publicationId)
    {
        var detail = issue.StatusCode is null
            ? issue.Detail
            : $"{issue.Detail} HTTP {issue.StatusCode.Value.ToString(CultureInfo.InvariantCulture)}.";

        return new OperateCapabilityState(
            Surface,
            issue.State,
            issue.Contract ?? contract,
            $"Publication '{publicationId}': {detail}")
        { StatusCode = issue.StatusCode };
    }
}

// An empty publication-id list shows every registry publication; a non-empty list is read id by id.
public sealed class PublishingWorkspaceOptions
{
    public PublishingWorkspaceOptions(IReadOnlyList<string> publicationIds)
    {
        ArgumentNullException.ThrowIfNull(publicationIds);
        PublicationIds = publicationIds;
    }

    public IReadOnlyList<string> PublicationIds { get; }

    public static PublishingWorkspaceOptions FromConfiguredList(string? configuredList)
    {
        if (string.IsNullOrWhiteSpace(configuredList))
        {
            return new PublishingWorkspaceOptions([]);
        }

        var ids = configuredList
            .Split([',', ';', '\n', '\r', '\t', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        return new PublishingWorkspaceOptions(ids);
    }
}
