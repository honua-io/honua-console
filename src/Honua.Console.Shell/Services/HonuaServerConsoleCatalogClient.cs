using Honua.Console.Contracts;

namespace Honua.Console.Shell.Services;

// Map-package, embed, and open-data reads surface unsupported or unavailable when the package document or anonymous token is not server-backed, and they do not substitute mock data.
public sealed class HonuaServerConsoleCatalogClient : IConsoleCatalogClient
{
    private const string OpenDataUnavailableMessage = "This public open-data item is not available.";
    private const int OpenDataPageSize = 50;
    private const int MaxOpenDataPages = 4;
    private const int ContentPageSize = 200;
    private const int MaxContentPages = 10;

    private static readonly HonuaAdminEndpointIssue MissingContentBinding = new(
        "Unavailable", "GET /api/v1/console/content", UnsupportedConsoleCatalogClient.MissingBindingMessage);

    private readonly IHonuaConsoleContentClient _client;
    private readonly IHonuaOpenDataClient? _openData;

    public HonuaServerConsoleCatalogClient(IHonuaConsoleContentClient client, IHonuaOpenDataClient? openData = null)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _openData = openData;
    }

    public async Task<CatalogSearchResult> SearchAsync(
        CatalogListRequest request,
        CatalogReadContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);

        var query = ConsoleContentMapper.ToListQuery(request);
        if (!string.IsNullOrWhiteSpace(request.Type) && query.ItemType is null)
        {
            return CatalogSearchResult.Failed(
                request,
                CatalogReadStatus.UnsupportedContentBinding,
                $"The connected server does not support filtering catalog items by '{request.Type}'.");
        }

        if (!string.IsNullOrWhiteSpace(request.Sharing) && query.Visibility is null)
        {
            return CatalogSearchResult.Failed(
                request,
                CatalogReadStatus.UnsupportedContentBinding,
                "The connected server does not support filtering catalog items by that visibility.");
        }

        var read = await ReadContentAsync(query, cancellationToken).ConfigureAwait(false);
        if (read.Issue is { } issue)
        {
            // A failed read is never shown as an empty or complete catalog.
            return ToSearchFailure(issue, request);
        }

        return ToSearchResult(read, request, context);
    }

    private static CatalogSearchResult ToSearchResult(ContentRead read, CatalogListRequest request, CatalogReadContext context)
    {
        var summaries = read.Items
            .Where(item => ConsoleContentMapper.IsVisibleToContext(item, context))
            .Select(ConsoleContentMapper.ToSummary)
            .WithTag(request.Tag)
            .SortedFor(request)
            .ToArray();
        return new CatalogSearchResult(summaries, summaries.CountByType(), request)
        {
            HasMoreItems = read.HasMore,
            ItemsRead = read.Items.Count,
            ServerTotal = read.Total
        };
    }

    // The server list has no tag filter and no sort, so both are applied to every item read here.
    private async Task<ContentRead> ReadContentAsync(HonuaConsoleContentListQuery query, CancellationToken cancellationToken)
    {
        var items = new Dictionary<string, HonuaConsoleContentItem>(StringComparer.Ordinal);
        var total = 0;
        string? cursor = null;
        for (var page = 0; page < MaxContentPages; page++)
        {
            var result = await _client
                .ListAsync(query with { Cursor = cursor, Limit = ContentPageSize }, cancellationToken)
                .ConfigureAwait(false);
            if (result.Data is null)
            {
                return new ContentRead { Issue = result.Issue ?? MissingContentBinding };
            }

            foreach (var item in result.Data.Items ?? [])
            {
                items[item.Id] = item;
            }

            total = result.Data.Total;
            cursor = result.Data.NextCursor;
            if (string.IsNullOrEmpty(cursor))
            {
                break;
            }
        }

        return new ContentRead { Items = [.. items.Values], Total = total, NextCursor = cursor };
    }

    private sealed record ContentRead
    {
        public IReadOnlyList<HonuaConsoleContentItem> Items { get; init; } = [];

        public int Total { get; init; }

        public string? NextCursor { get; init; }

        public bool HasMore => !string.IsNullOrEmpty(NextCursor);

        public HonuaAdminEndpointIssue? Issue { get; init; }
    }

    public async Task<CatalogItemReadResult> GetCatalogItemAsync(
        string idOrSlug,
        CatalogReadContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(idOrSlug);
        ArgumentNullException.ThrowIfNull(context);

        if (context.Anonymous)
        {
            return CatalogItemReadResult.Denied(CatalogReadStatus.Unavailable, "Sign in to open this catalog item.");
        }

        var result = await _client.GetAsync(idOrSlug, cancellationToken).ConfigureAwait(false);
        if (result.Data is null)
        {
            return ToItemFailure(result.Issue);
        }

        if (!ConsoleContentMapper.IsVisibleToContext(result.Data, context))
        {
            return CatalogItemReadResult.Denied(
                CatalogReadStatus.Unavailable,
                "This link is unavailable or no longer grants access.");
        }

        return CatalogItemReadResult.Allowed(ConsoleContentMapper.ToDetail(result.Data));
    }

    // Public pages read the server's anonymous open-data routes, never the admin content routes:
    // the server decides eligibility, and Console shows only what an anonymous reader may open.
    public async Task<CatalogItemReadResult> GetOpenDataItemAsync(
        string idOrSlug,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(idOrSlug);
        if (_openData is null)
        {
            return CatalogItemReadResult.Denied(CatalogReadStatus.Unavailable, UnsupportedConsoleCatalogClient.MissingBindingMessage);
        }

        var result = await _openData.GetDatasetAsync(idOrSlug, cancellationToken).ConfigureAwait(false);
        return result.Data is null
            ? ToItemFailure(result.Issue, OpenDataUnavailableMessage)
            : CatalogItemReadResult.Allowed(OpenDataPageMapper.ToDetail(result.Data), anonymousRead: true);
    }

    public async Task<CatalogSearchResult> ListOpenDataItemsAsync(CancellationToken cancellationToken = default)
    {
        var request = new CatalogListRequest { Sharing = CatalogSharingTiers.Public };
        if (_openData is null)
        {
            return CatalogSearchResult.Failed(request, CatalogReadStatus.Unavailable, UnsupportedConsoleCatalogClient.MissingBindingMessage);
        }

        var summaries = new List<ConsoleContentSummary>();
        string? cursor = null;
        for (var page = 0; page < MaxOpenDataPages; page++)
        {
            var result = await _openData.ListDatasetsAsync(cursor, OpenDataPageSize, cancellationToken).ConfigureAwait(false);
            if (result.Data is null)
            {
                return ToSearchFailure(result.Issue, request);
            }

            summaries.AddRange(result.Data.Items.Select(static entry => OpenDataPageMapper.ToSummary(entry.Page, entry.ItemType)));
            cursor = result.Data.NextCursor;
            if (string.IsNullOrEmpty(cursor))
            {
                break;
            }
        }

        return new CatalogSearchResult(summaries, summaries.CountByType(), request)
        {
            HasMoreItems = !string.IsNullOrEmpty(cursor)
        };
    }

    public async Task<MapReadResult> GetMapAsync(
        string mapId,
        CatalogReadContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mapId);
        ArgumentNullException.ThrowIfNull(context);

        if (context.Anonymous)
        {
            return MapReadResult.Denied(CatalogReadStatus.Unavailable, "Sign in to open this saved map.");
        }

        var result = await _client.GetAsync(mapId, cancellationToken).ConfigureAwait(false);
        if (result.Data is null)
        {
            return ToMapFailure(result.Issue, "The requested map was not found.");
        }

        if (!ConsoleContentMapper.IsMap(result.Data))
        {
            return MapReadResult.Denied(
                CatalogReadStatus.Missing,
                "The requested map was not found.");
        }

        if (!ConsoleContentMapper.IsVisibleToContext(result.Data, context))
        {
            return MapReadResult.Denied(
                CatalogReadStatus.Unavailable,
                "This map link is unavailable or no longer grants access.");
        }

        return MapReadResult.Allowed(ConsoleContentMapper.ToMap(result.Data));
    }

    public async Task<MapReadResult> GetDraftMapAsync(
        string sourceItemId,
        CatalogReadContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceItemId);
        ArgumentNullException.ThrowIfNull(context);

        if (context.Anonymous)
        {
            return MapReadResult.Denied(
                CatalogReadStatus.Unavailable,
                "Sign in to hydrate a draft map from catalog content.");
        }

        var result = await _client.GetAsync(sourceItemId, cancellationToken).ConfigureAwait(false);
        if (result.Data is null)
        {
            return ToMapFailure(result.Issue, "The source item for this draft map was not found.");
        }

        if (!ConsoleContentMapper.IsDraftMapSource(result.Data))
        {
            return MapReadResult.Denied(
                CatalogReadStatus.UnsupportedServiceMetadata,
                "Draft maps can only be hydrated from supported catalog services or layers.");
        }

        return MapReadResult.Allowed(ConsoleContentMapper.ToDraftMap(result.Data));
    }

    public async Task<MapReadResult> AuthorizeEmbedAsync(
        string mapId,
        EmbedRouteOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mapId);
        ArgumentNullException.ThrowIfNull(options);

        if (options.QueryStringCarriedToken)
        {
            return MapReadResult.Denied(
                CatalogReadStatus.Unavailable,
                "Embed bearer tokens must be supplied in the URL fragment.");
        }

        var result = await _client.GetAsync(mapId, cancellationToken).ConfigureAwait(false);
        if (result.Data is null)
        {
            return ToMapFailure(result.Issue, "The embedded map was not found.");
        }

        if (!ConsoleContentMapper.IsMap(result.Data))
        {
            return MapReadResult.Denied(
                CatalogReadStatus.Missing,
                "The embedded map was not found.");
        }

        // honua-server#1162 surfaces the item's embed RBAC verb; the anonymous embed-token resolution
        // path lives behind the Console Share facet (ConsoleShareEndpoints embed tokens) and is not yet
        // projected for anonymous Console viewer reads. Surface a typed unavailable state for non-public
        // maps rather than fabricating a token check.
        if (!ConsoleContentMapper.HasEmbedAction(result.Data))
        {
            return MapReadResult.Denied(
                CatalogReadStatus.Unavailable,
                "This map is not embeddable.");
        }

        if (!ConsoleContentMapper.IsPublic(result.Data))
        {
            return MapReadResult.Denied(
                CatalogReadStatus.UnsupportedContentBinding,
                "Anonymous embed-token resolution is served by the Console Share facet, which is not yet "
                + "bound for anonymous viewer reads in Console.");
        }

        return MapReadResult.Allowed(ConsoleContentMapper.ToMap(result.Data), anonymousRead: true);
    }

    private static CatalogSearchResult ToSearchFailure(HonuaAdminEndpointIssue? issue, CatalogListRequest request)
    {
        var status = ConsoleContentMapper.ToReadStatus(issue);
        var message = issue?.Detail ?? UnsupportedConsoleCatalogClient.MissingBindingMessage;
        return CatalogSearchResult.Failed(request, status, message);
    }

    private static CatalogItemReadResult ToItemFailure(HonuaAdminEndpointIssue? issue, string? notFoundMessage = null)
    {
        var status = ConsoleContentMapper.ToReadStatus(issue);
        var message = status == CatalogReadStatus.Missing
            ? notFoundMessage ?? "The requested catalog item was not found."
            : issue?.Detail ?? UnsupportedConsoleCatalogClient.MissingBindingMessage;
        return CatalogItemReadResult.Denied(status, message);
    }

    private static MapReadResult ToMapFailure(HonuaAdminEndpointIssue? issue, string notFoundMessage)
    {
        var status = ConsoleContentMapper.ToReadStatus(issue);
        var message = status == CatalogReadStatus.Missing
            ? notFoundMessage
            : issue?.Detail ?? UnsupportedConsoleCatalogClient.MissingBindingMessage;
        return MapReadResult.Denied(status, message);
    }
}
