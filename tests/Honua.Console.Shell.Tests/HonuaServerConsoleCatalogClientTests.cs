using System.Net;
using System.Text;
using System.Text.Json;
using Honua.Console.Contracts;
using Honua.Console.Shell.Services;

namespace Honua.Console.Shell.Tests;

public sealed class HonuaServerConsoleCatalogClientTests
{
    private static readonly Uri BaseUri = new("https://console.honua.test");

    [Theory]
    [InlineData("form")]
    [InlineData("workflow")]
    [InlineData("unknown-kind")]
    [InlineData("saved-map")]
    [InlineData("generated-app")]
    public async Task Search_UnsupportedKind_DoesNotFetchUnfilteredItems(string kind)
    {
        var calls = 0;
        var handler = new RecordingHandler(_ =>
        {
            calls++;
            return Envelope(new HonuaConsoleContentListResponse());
        });
        var catalog = CreateCatalog(handler);
        var request = new CatalogListRequest { Type = kind };

        var result = await catalog.SearchAsync(request, CatalogReadContext.Authenticated);

        Assert.False(result.Succeeded);
        Assert.Equal(CatalogReadStatus.UnsupportedContentBinding, result.Status);
        Assert.Contains(kind, result.FailureMessage, StringComparison.Ordinal);
        Assert.Same(request, result.Request);
        Assert.Empty(result.Items);
        Assert.Equal(0, calls);
    }

    [Theory]
    [InlineData("dataset")]
    [InlineData("map")]
    [InlineData("app")]
    public async Task Search_CanonicalKind_PreservesFilterAndSummary(string kind)
    {
        HttpRequestMessage? captured = null;
        var handler = new RecordingHandler(request =>
        {
            captured = request;
            return Envelope(new HonuaConsoleContentListResponse
            {
                Total = 1,
                Items = [Item("canonical-1", "coastal", kind, "organization", actions: ["view"])]
            });
        });

        var result = await CreateCatalog(handler).SearchAsync(
            new CatalogListRequest { Type = kind }, CatalogReadContext.Authenticated);

        Assert.True(result.Succeeded);
        Assert.NotNull(captured);
        Assert.Contains($"itemType={kind}", captured.RequestUri!.Query, StringComparison.Ordinal);
        var summary = Assert.Single(result.Items);
        Assert.Equal(kind, summary.Type);
        Assert.Equal(1, result.TypeCounts[kind]);
        Assert.Equal(kind == "map", summary.ViewerSupport.CanOpenInViewer);
        Assert.False(summary.ViewerSupport.CanEditInStudio);
    }

    [Fact]
    public async Task Search_AnonymousDataset_HidesNonPublicProjection()
    {
        var handler = new RecordingHandler(_ => Envelope(new HonuaConsoleContentListResponse
        {
            Total = 2,
            Items =
            [
                Item("public-dataset", "coast", "dataset", "public", actions: ["view"]),
                Item("internal-dataset", "inland", "dataset", "organization", actions: ["view"])
            ]
        }));

        var result = await CreateCatalog(handler).SearchAsync(
            new CatalogListRequest { Type = "dataset" }, CatalogReadContext.AnonymousPublicLink(token: null));

        Assert.True(result.Succeeded);
        Assert.Equal("public-dataset", Assert.Single(result.Items).Id);
    }

    [Fact]
    public async Task Search_SendsAdminAuthAndProjectedFilters_AndMapsRbacBackedSummaries()
    {
        HttpRequestMessage? captured = null;
        var handler = new RecordingHandler(request =>
        {
            captured = request;
            return Envelope(new HonuaConsoleContentListResponse
            {
                Total = 2,
                Items =
                [
                    Item("svc-1", "coastal", "service", "public", actions: ["view", "embed"]),
                    Item("map-1", "storm", "map", "organization", actions: ["view", "edit", "publish", "share", "administer"])
                ]
            });
        });
        var catalog = CreateCatalog(handler, apiKey: "admin-secret");

        var result = await catalog.SearchAsync(
            new CatalogListRequest { Query = "flood", Type = "map", Sharing = CatalogSharingTiers.Organization, Owner = "resilience" },
            CatalogReadContext.Authenticated);

        Assert.NotNull(captured);
        Assert.Equal("/api/v1/console/content/", captured!.RequestUri!.AbsolutePath);
        var query = captured.RequestUri.Query;
        // Canonical kind and owner/query pass through; visibility maps to server scope.
        Assert.Contains("itemType=map", query, StringComparison.Ordinal);
        Assert.Contains("visibility=organization", query, StringComparison.Ordinal);
        Assert.Contains("owner=resilience", query, StringComparison.Ordinal);
        Assert.Contains("q=flood", query, StringComparison.Ordinal);
        Assert.True(captured.Headers.TryGetValues("X-API-Key", out var keys));
        Assert.Equal("admin-secret", keys!.Single());

        // RBAC verbs drive the resolved role.
        var map = Assert.Single(result.Items, summary => summary.Id == "map-1");
        Assert.Equal("map", map.Type);
        Assert.Equal("owner", map.ResolvedRole);
        Assert.True(map.ViewerSupport.CanOpenInViewer);
        Assert.True(map.ViewerSupport.CanEditInStudio);
        Assert.Equal(CatalogSharingTiers.Organization, map.Access.Sharing);

        var service = Assert.Single(result.Items, summary => summary.Id == "svc-1");
        Assert.Equal("service", service.Type);
        Assert.Equal("viewer", service.ResolvedRole);
        Assert.True(service.Access.Embeddable);
        Assert.Equal(2, result.TypeCounts.Values.Sum());
    }

    [Fact]
    public async Task Search_AnonymousContext_HidesNonPublicServerItems()
    {
        var handler = new RecordingHandler(_ => Envelope(new HonuaConsoleContentListResponse
        {
            Total = 2,
            Items =
            [
                Item("pub-1", "open", "service", "public", actions: ["view"]),
                Item("org-1", "internal", "dashboard", "organization", actions: ["view"])
            ]
        }));
        var catalog = CreateCatalog(handler);

        var result = await catalog.SearchAsync(
            new CatalogListRequest(),
            CatalogReadContext.AnonymousPublicLink(token: null));

        Assert.Contains(result.Items, summary => summary.Id == "pub-1");
        Assert.DoesNotContain(result.Items, summary => summary.Id == "org-1");
    }

    [Fact]
    public async Task GetCatalogItem_MapsProvenanceAndLifecycleCapabilities()
    {
        var handler = new RecordingHandler(_ => Envelope(Item(
            "rep-1",
            "quarterly",
            "report",
            "team",
            actions: ["view", "edit"],
            lifecycle: "published",
            provenance: [new HonuaConsoleProvenanceRef { Kind = "studio-artifact", ItemId = "draft-9", Rel = "generated-by" }])));
        var catalog = CreateCatalog(handler);

        var item = await catalog.GetCatalogItemAsync("rep-1", CatalogReadContext.Authenticated);

        Assert.Equal(CatalogReadStatus.Allowed, item.Status);
        Assert.Equal("report", item.Item!.Summary.Type);
        Assert.Equal(CatalogSharingTiers.Group, item.Item.Summary.Access.Sharing);
        Assert.Contains("metadata-v2", item.Item.Capabilities);
        Assert.Contains("lifecycle:published", item.Item.Capabilities);
        var lineage = Assert.Single(item.Item.Lineage);
        Assert.Equal("draft-9", lineage.ItemId);
        Assert.Equal("consumer", lineage.Direction);
    }

    [Fact]
    public async Task OperatorDetailReads_RequireSignInBeforeSendingRequests()
    {
        var handler = new RecordingHandler(_ => throw new InvalidOperationException("Operator reads require sign-in."));
        var catalog = CreateCatalog(handler);
        var context = CatalogReadContext.AnonymousPublicLink(token: null);

        var item = await catalog.GetCatalogItemAsync("catalog-item", context);
        var map = await catalog.GetMapAsync("saved-map", context);

        Assert.Equal(CatalogReadStatus.Unavailable, item.Status);
        Assert.Null(item.Item);
        Assert.Equal(CatalogReadStatus.Unavailable, map.Status);
        Assert.Null(map.Map);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task GetCatalogItem_ServerNotFound_MapsToMissingStatus()
    {
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        var catalog = CreateCatalog(handler);

        var item = await catalog.GetCatalogItemAsync("ghost", CatalogReadContext.Authenticated);

        Assert.Equal(CatalogReadStatus.Missing, item.Status);
    }

    [Fact]
    public async Task GetCatalogItem_ServerForbidden_MapsToForbiddenStatus()
    {
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.Forbidden));
        var catalog = CreateCatalog(handler);

        var item = await catalog.GetCatalogItemAsync("locked", CatalogReadContext.Authenticated);

        Assert.Equal(CatalogReadStatus.Forbidden, item.Status);
    }

    [Fact]
    public async Task Search_ServerUnavailable_ReturnsTypedFailureNotEmptyResult()
    {
        // Regression for issue #272: a failed list read must surface a TYPED failure (Succeeded == false),
        // not an empty-but-successful result that is indistinguishable from a genuine empty catalog.
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        var catalog = CreateCatalog(handler);

        var result = await catalog.SearchAsync(new CatalogListRequest(), CatalogReadContext.Authenticated);

        Assert.False(result.Succeeded);
        Assert.Equal(CatalogReadStatus.Unavailable, result.Status);
        // Never fabricates content on failure.
        Assert.Empty(result.Items);
        Assert.Empty(result.TypeCounts);
    }

    [Fact]
    public async Task Search_ServerReturnsEmptyList_ReturnsSuccessfulEmptyResult()
    {
        // The companion to the failure case: a successful read with zero items is a genuine empty catalog.
        var handler = new RecordingHandler(_ => Envelope(new HonuaConsoleContentListResponse { Total = 0, Items = [] }));
        var catalog = CreateCatalog(handler);

        var result = await catalog.SearchAsync(new CatalogListRequest(), CatalogReadContext.Authenticated);

        Assert.True(result.Succeeded);
        Assert.Equal(CatalogReadStatus.Allowed, result.Status);
        Assert.Empty(result.Items);
    }

    [Fact]
    public async Task GetMapPackage_NonMapItem_IsMissing()
    {
        var handler = new RecordingHandler(_ => Envelope(Item("svc-1", "service-item", "service", "public", actions: ["view"])));
        var catalog = CreateCatalog(handler);

        var map = await catalog.GetMapAsync("svc-1", CatalogReadContext.Authenticated);

        Assert.Equal(CatalogReadStatus.Missing, map.Status);
    }

    [Fact]
    public async Task GetMapPackage_Map_BindsSummary()
    {
        var handler = new RecordingHandler(_ => Envelope(Item("map-1", "storm", "map", "public", actions: ["view", "edit"])));
        var catalog = CreateCatalog(handler);

        var map = await catalog.GetMapAsync("map-1", CatalogReadContext.Authenticated);

        Assert.Equal(CatalogReadStatus.Allowed, map.Status);
        Assert.Equal("map", map.Map!.Summary.Type);
    }

    [Fact]
    public async Task GetDraftMap_AnonymousContext_RequiresSignIn()
    {
        var handler = new RecordingHandler(_ => throw new InvalidOperationException("must not call server"));
        var catalog = CreateCatalog(handler);

        var draft = await catalog.GetDraftMapAsync("svc-1", CatalogReadContext.AnonymousPublicLink(token: null));

        Assert.Equal(CatalogReadStatus.Unavailable, draft.Status);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task GetDraftMap_FromServiceSource_HydratesDraft()
    {
        var handler = new RecordingHandler(_ => Envelope(Item("svc-1", "hydrants", "service", "organization", actions: ["view", "edit"])));
        var catalog = CreateCatalog(handler);

        var draft = await catalog.GetDraftMapAsync("svc-1", CatalogReadContext.Authenticated);

        Assert.Equal(CatalogReadStatus.Allowed, draft.Status);
        Assert.Equal("draft-svc-1", draft.Map!.Summary.Id);
        Assert.Equal("map", draft.Map.Summary.Type);
        Assert.False(draft.Map.Summary.Access.Embeddable);
    }

    [Fact]
    public async Task GetDraftMap_FromMapSource_IsUnsupportedServiceMetadata()
    {
        var handler = new RecordingHandler(_ => Envelope(Item("map-1", "storm", "map", "public", actions: ["view"])));
        var catalog = CreateCatalog(handler);

        var draft = await catalog.GetDraftMapAsync("map-1", CatalogReadContext.Authenticated);

        Assert.Equal(CatalogReadStatus.UnsupportedServiceMetadata, draft.Status);
    }

    [Fact]
    public async Task AuthorizeEmbed_QueryStringToken_IsRejected()
    {
        var handler = new RecordingHandler(_ => throw new InvalidOperationException("must not call server"));
        var catalog = CreateCatalog(handler);

        var embed = await catalog.AuthorizeEmbedAsync(
            "map-1",
            EmbedRouteOptions.FromUri("https://console.honua.test/embed/maps/map-1?embedToken=abc"));

        Assert.Equal(CatalogReadStatus.Unavailable, embed.Status);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task AuthorizeEmbed_NonEmbeddableMap_IsUnavailable()
    {
        var handler = new RecordingHandler(_ => Envelope(Item("map-1", "storm", "map", "public", actions: ["view"])));
        var catalog = CreateCatalog(handler);

        var embed = await catalog.AuthorizeEmbedAsync(
            "map-1",
            EmbedRouteOptions.FromUri("https://console.honua.test/embed/maps/map-1#embedToken=abc"));

        Assert.Equal(CatalogReadStatus.Unavailable, embed.Status);
    }

    [Fact]
    public async Task AuthorizeEmbed_NonPublicEmbeddableMap_SurfacesShareFacetGap()
    {
        var handler = new RecordingHandler(_ => Envelope(Item("map-1", "storm", "map", "organization", actions: ["view", "embed"])));
        var catalog = CreateCatalog(handler);

        var embed = await catalog.AuthorizeEmbedAsync(
            "map-1",
            EmbedRouteOptions.FromUri("https://console.honua.test/embed/maps/map-1#embedToken=abc"));

        Assert.Equal(CatalogReadStatus.UnsupportedContentBinding, embed.Status);
        Assert.Contains("Share facet", embed.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AuthorizeEmbed_PublicEmbeddableMap_IsAllowedAnonymous()
    {
        var handler = new RecordingHandler(_ => Envelope(Item("map-1", "storm", "map", "public", actions: ["view", "embed"])));
        var catalog = CreateCatalog(handler);

        var embed = await catalog.AuthorizeEmbedAsync(
            "map-1",
            EmbedRouteOptions.FromUri("https://console.honua.test/embed/maps/map-1#embedToken=abc"));

        Assert.Equal(CatalogReadStatus.Allowed, embed.Status);
        Assert.True(embed.AnonymousRead);
    }

    [Fact]
    public async Task GetOpenDataItem_ReadsAnonymousOpenDataRouteWithoutApiKey()
    {
        var handler = new RecordingHandler(_ => Envelope(new HonuaOpenDataPage { ItemId = "svc-1", Title = "Coastal", PublisherName = "publisher" }));
        var catalog = CreateCatalog(handler, apiKey: "admin-key");

        var openData = await catalog.GetOpenDataItemAsync("svc-1");

        Assert.Equal(CatalogReadStatus.Allowed, openData.Status);
        Assert.True(openData.AnonymousRead);
        Assert.Equal("Coastal", openData.Item!.Summary.Title);
        var request = Assert.Single(handler.Requests);
        Assert.Equal("/api/v1/open-data/datasets/svc-1", request.RequestUri!.AbsolutePath);
        Assert.False(request.Headers.Contains("X-API-Key"));
    }

    [Fact]
    public async Task GetOpenDataItem_CarriesLicenseAndContactForTheSharePage()
    {
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                """{"success":true,"data":{"itemId":"svc-1","license":"CC BY 4.0","contactName":"GIS desk","contactEmail":"gis@example.com"}}""",
                Encoding.UTF8,
                "application/json")
        });

        var item = (await CreateCatalog(handler).GetOpenDataItemAsync("svc-1")).Item!;

        Assert.Equal("CC BY 4.0", Assert.Single(item.Bindings, binding => binding.Name == "license").Target);
        Assert.Equal("GIS desk · gis@example.com", Assert.Single(item.Bindings, binding => binding.Name == "contact").Target);
    }

    [Fact]
    public async Task GetOpenDataItem_ServerNotFound_IsMissing()
    {
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        var catalog = CreateCatalog(handler);

        var openData = await catalog.GetOpenDataItemAsync("svc-1");

        Assert.Equal(CatalogReadStatus.Missing, openData.Status);
        Assert.Null(openData.Item);
    }

    [Fact]
    public async Task OpenDataReads_WithoutOpenDataClient_AreUnavailableAndNeverUseContentRoutes()
    {
        var handler = new RecordingHandler(_ => Envelope(Item("svc-1", "coastal", "service", "public", actions: ["view"])));
        var client = new HonuaConsoleContentHttpClient(new HttpClient(handler) { BaseAddress = BaseUri }, new HonuaConsoleContentClientOptions(BaseUri));
        var catalog = new HonuaServerConsoleCatalogClient(client);

        Assert.Equal(CatalogReadStatus.Unavailable, (await catalog.GetOpenDataItemAsync("svc-1")).Status);
        Assert.False((await catalog.ListOpenDataItemsAsync()).Succeeded);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task ListOpenDataItems_FollowsCursorAndLinksByItemId()
    {
        var handler = new RecordingHandler(request => Envelope(request.RequestUri!.Query.Contains("cursor=", StringComparison.Ordinal)
            ? new HonuaOpenDataDatasetList { Items = [Entry("lyr-2", "layer")] }
            : new HonuaOpenDataDatasetList { Items = [Entry("svc-1", "service")], NextCursor = "next" }));
        var catalog = CreateCatalog(handler, apiKey: "admin-key");

        var result = await catalog.ListOpenDataItemsAsync();

        Assert.True(result.Succeeded);
        Assert.Equal(["svc-1", "lyr-2"], result.Items.Select(item => item.Id).ToArray());
        Assert.All(result.Items, item => Assert.Equal(item.Id, item.Slug));
        Assert.All(result.Items, item => Assert.True(item.Access.OpenData));
        Assert.Equal(["service", "layer"], result.Items.Select(item => item.Type).ToArray());
        Assert.All(handler.Requests, request => Assert.Equal("/api/v1/open-data/datasets", request.RequestUri!.AbsolutePath));
        Assert.All(handler.Requests, request => Assert.False(request.Headers.Contains("X-API-Key")));
    }

    [Fact]
    public async Task ListOpenDataItems_ReportsRemainingItemsAtPageLimit()
    {
        var page = 0;
        var handler = new RecordingHandler(_ =>
        {
            page++;
            return Envelope(new HonuaOpenDataDatasetList
            {
                Items = [Entry($"svc-{page}", "service")],
                NextCursor = $"page-{page + 1}"
            });
        });

        var result = await CreateCatalog(handler).ListOpenDataItemsAsync();

        Assert.True(result.Succeeded);
        Assert.True(result.HasMoreItems);
        Assert.Equal(4, result.Items.Count);
        Assert.Equal(4, handler.Requests.Count);
    }

    private static HonuaOpenDataDatasetEntry Entry(string id, string itemType) =>
        new() { ItemType = itemType, Page = new HonuaOpenDataPage { ItemId = id, Title = id } };

    private static HonuaServerConsoleCatalogClient CreateCatalog(RecordingHandler handler, string? apiKey = null)
    {
        var httpClient = new HttpClient(handler) { BaseAddress = BaseUri };
        var client = new HonuaConsoleContentHttpClient(httpClient, new HonuaConsoleContentClientOptions(BaseUri, apiKey));
        var openData = new HonuaOpenDataHttpClient(new HttpClient(handler) { BaseAddress = BaseUri }, BaseUri);
        return new HonuaServerConsoleCatalogClient(client, openData);
    }

    private static HonuaConsoleContentItem Item(
        string id,
        string name,
        string itemType,
        string visibility,
        string[]? actions = null,
        string? lifecycle = null,
        HonuaConsoleProvenanceRef[]? provenance = null)
    {
        return new HonuaConsoleContentItem
        {
            Id = id,
            Name = name,
            Title = $"{name} title",
            Description = $"{name} description",
            ItemType = itemType,
            Visibility = visibility,
            OwnerId = "owner-1",
            Lifecycle = lifecycle,
            Actions = actions ?? [],
            Provenance = provenance ?? [],
            UpdatedAt = new DateTimeOffset(2026, 5, 24, 8, 0, 0, TimeSpan.Zero),
            CreatedAt = new DateTimeOffset(2026, 5, 20, 8, 0, 0, TimeSpan.Zero),
            Generation = 3
        };
    }

    private static HttpResponseMessage Envelope<T>(T data)
    {
        var json = JsonSerializer.Serialize(new EnvelopeDto<T>(true, data, null));
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
    }

    private sealed record EnvelopeDto<T>(bool success, T data, string? message);

    private sealed class RecordingHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(responder(request));
        }
    }
}
