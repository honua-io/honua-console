using Bunit;
using Honua.Console.Shell.Components.Operate;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed class DatasetPageRenderTests
{
    [Fact]
    public void Datasets_V4CatalogListsEveryDatasetWithTypeRoutesAndPublishActions()
    {
        var (context, registry) = CreateContext(new ConsoleV4Options { Enabled = true });
        using var ctx = context;
        ctx.Services.GetRequiredService<NavigationManager>().NavigateTo("/console/operate/data?focus=parcels");
        var page = ctx.Render<OperateDataPage>();
        page.WaitForAssertion(() => Assert.Single(page.FindAll("[data-layer-preview-catalog]")));

        Assert.Empty(page.FindAll("[data-resource-tree]"));
        Assert.Equal("Datasets", page.Find(".console-page-heading-v4 h1").TextContent);
        Assert.Equal("/console/operate/data/new", page.Find(".console-page-heading-v4 a.console-button").GetAttribute("href"));
        Assert.Contains("parcels", page.Find("[data-layer-preview] h2").TextContent);
        Assert.Equal(["Type", "Title", "Table", "Service", "Preview"],
            page.FindAll("[data-layer-preview-catalog] thead th").Select(th => th.TextContent));
        var parcels = page.Find("tr[data-resource-node='parcels']");
        Assert.Equal("true", parcels.GetAttribute("aria-current"));
        Assert.Equal("Polygon", parcels.QuerySelector("[data-catalog-row-type]")!.TextContent);
        Assert.Equal("/console/operate/services/Public%20parcels/settings",
            parcels.QuerySelector("[data-catalog-service='Public parcels'] a")!.GetAttribute("href"));
        Assert.Equal("/console/operate/services/Public%20parcels/settings?tab=protocols",
            parcels.QuerySelector("[data-catalog-protocols]")!.GetAttribute("href"));
        Assert.NotNull(parcels.QuerySelector("[data-catalog-map]"));
        Assert.Empty(parcels.QuerySelectorAll("[data-catalog-route]"));
        Assert.Empty(parcels.QuerySelectorAll("[data-catalog-all-formats]"));
        Assert.Empty(parcels.QuerySelectorAll("[data-expose]"));
        var draft = page.Find("tr[data-resource-node='draft']");
        Assert.Equal("Not served", draft.QuerySelector("[data-catalog-row-type]")!.TextContent);
        Assert.Equal("Not published", draft.QuerySelectorAll("td")[3].TextContent.Trim());
        Assert.Equal("/console/operate/data/new?source=existingresource&resource=draft",
            draft.QuerySelector("[data-publish]")!.GetAttribute("href"));
        Assert.Equal("Results 1 to 2 (out of 2 layers)", page.Find("[data-catalog-results]").TextContent);
        Assert.Equal("parcels", Assert.Single(registry.Current.Selection).ResourceId);
        Assert.DoesNotContain("private_change", System.Text.Json.JsonSerializer.Serialize(registry.Current));
        Assert.Equal(0, registry.Current.Unsaved.PendingOperationCount);
        CatalogAdminPreview.Capture("data-datasets-focused", page.Markup);
    }

    [Fact]
    public void Datasets_V4FocusQueryAndMapActionSelectTheCanonicalResource()
    {
        var (context, registry) = CreateContext(new ConsoleV4Options { Enabled = true });
        using var ctx = context;
        var navigation = ctx.Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("/console/operate/data?focus=draft");
        var page = ctx.Render<OperateDataPage>();
        page.WaitForAssertion(() => Assert.Single(page.FindAll("[data-preview-empty]")));
        Assert.Contains("not published yet", page.Find("[data-preview-empty]").TextContent);
        Assert.Equal("draft", Assert.Single(registry.Current.Selection).ResourceId);

        page.Find("tr[data-resource-node='parcels'] [data-catalog-map]").Click();
        Assert.Equal("parcels", Assert.Single(registry.Current.Selection).ResourceId);
        Assert.Contains("parcels", page.Find("[data-layer-preview] h2").TextContent);
        CatalogAdminPreview.Capture("data-datasets", page.Markup);
    }

    [Fact]
    public void Datasets_FormatsNegativeEstimatedRowsAsEmDash()
    {
        var (context, _) = CreateContext(new ConsoleV4Options { Enabled = true }, new DatasetDataSource(
            connections: [Connection("conn-a")]));
        using var ctx = context;
        ctx.Services.AddSingleton<IServiceLayerPublishOperation>(new UnanalyzedRowEstimates());

        var page = ctx.Render<OperateDataPage>();

        page.WaitForAssertion(() => Assert.Equal(
            ["—", "—", "0", "1,250"],
            page.FindAll("[data-unpublished-table]").Select(row => row.QuerySelectorAll("td")[4].TextContent)));
    }

    [Fact]
    public void Datasets_V4TypeFilterAndSearchNarrowRowsAndAnnounceNoMatch()
    {
        var (context, _) = CreateContext(new ConsoleV4Options { Enabled = true });
        using var ctx = context;
        var page = ctx.Render<OperateDataPage>();
        page.WaitForAssertion(() => Assert.Single(page.FindAll("[data-layer-preview-catalog]")));

        page.Find("[data-catalog-type]").Change("Not served");
        Assert.Equal("draft", Assert.Single(page.FindAll("tbody tr")).GetAttribute("data-resource-node"));

        page.Find("[data-catalog-search]").Input(" no-such-layer");
        Assert.Equal(" no-such-layer", page.Find("[data-catalog-search]").GetAttribute("value"));
        Assert.Equal("No layers match this search.", page.Find("[role='status'][data-catalog-results]").TextContent);
        Assert.Empty(page.FindAll("tbody tr"));

        page.Find("[data-catalog-empty] button").Click();
        Assert.Equal(2, page.FindAll("tbody tr").Count);
        Assert.Equal("Results 1 to 2 (out of 2 layers)", page.Find("[data-catalog-results]").TextContent);
    }

    [Fact]
    public void Datasets_V4PagesLongInventoriesWithTheSharedPager()
    {
        var (context, _) = CreateContext(new ConsoleV4Options { Enabled = true }, new DatasetDataSource(extraDrafts: 28));
        using var ctx = context;
        var page = ctx.Render<OperateDataPage>();
        page.WaitForAssertion(() => Assert.Equal(25, page.FindAll("tbody tr").Count));
        Assert.Equal("Results 1 to 25 (out of 30 layers)", page.Find("[data-catalog-results]").TextContent);
        Assert.Single(page.FindAll("[data-layer-preview-catalog] .catalog-admin-paging"));
        CatalogAdminPreview.Capture("data-datasets-paged", page.Markup);
    }

    [Fact]
    public void LayerPreviewCatalog_PagesTwentyFiveRowsWithTheSharedPager()
    {
        using var ctx = CatalogContext();
        var catalog = ctx.Render<LayerPreviewCatalog>(parameters => parameters.Add(p => p.Rows, CatalogRows(30)));

        Assert.Equal(25, catalog.FindAll("tbody tr").Count);
        Assert.Equal("Results 1 to 25 (out of 30 layers)", catalog.Find("[data-catalog-results]").TextContent);
        Assert.True(catalog.Find(".catalog-admin-paging button").HasAttribute("disabled"));

        catalog.FindAll(".catalog-admin-paging button")[^1].Click();
        Assert.Equal(5, catalog.FindAll("tbody tr").Count);
        Assert.Equal("Results 26 to 30 (out of 30 layers)", catalog.Find("[data-catalog-results]").TextContent);

        catalog.Find("[data-catalog-type]").Change("Point");
        Assert.Equal(15, catalog.FindAll("tbody tr").Count);
        Assert.Empty(catalog.FindAll(".catalog-admin-paging"));
    }

    [Fact]
    public void LayerPreviewCatalog_RevealsTheSelectedLayerWhenTheSelectionChanges()
    {
        using var ctx = CatalogContext();
        var catalog = ctx.Render<LayerPreviewCatalog>(parameters => parameters.Add(p => p.Rows, CatalogRows(30)));
        catalog.FindAll(".catalog-admin-paging button")[^1].Click();
        Assert.Single(catalog.FindAll("tr[data-resource-node='layer-28']"));

        catalog.Render(parameters => parameters.Add(p => p.SelectedResourceId, "layer-02"));

        Assert.Equal("true", catalog.Find("tr[data-resource-node='layer-02']").GetAttribute("aria-current"));
        Assert.Equal("Results 1 to 25 (out of 30 layers)", catalog.Find("[data-catalog-results]").TextContent);
    }

    [Fact]
    public void LayerPreviewCatalog_MapActionPreviewsTheFirstServedRoute()
    {
        using var ctx = CatalogContext();
        LayerPreviewPane.PreviewSelection? selected = null;
        var catalog = ctx.Render<LayerPreviewCatalog>(parameters => parameters
            .Add(p => p.Rows, CatalogRows(3))
            .Add(p => p.OnPublicationSelected, (LayerPreviewPane.PreviewSelection selection) => selected = selection));

        catalog.Find("tr[data-resource-node='layer-02'] [data-catalog-map]").Click();

        Assert.Equal(new LayerPreviewPane.PreviewSelection("layer-02", "Layer 02", "ogc-features", "OGC API Features",
            "/ogc/features/collections/layer-02"), selected);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SharedResource_ProtocolSelectionKeepsTheSelectedService(bool enabled)
    {
        var (context, _) = CreateContext(new ConsoleV4Options { Enabled = enabled });
        using var ctx = context;
        ctx.Services.AddSingleton<IOperateTransitionDataSource>(new SharedResourceDataSource());
        ctx.Services.GetRequiredService<NavigationManager>().NavigateTo("/console/operate/data?focus=parcels");
        var page = ctx.Render<OperateDataPage>();
        page.WaitForAssertion(() => Assert.Equal("alpha", page.FindComponent<LayerPreviewPane>().Instance.Layer?.ServiceName));

        await page.InvokeAsync(() => page.FindComponent<LayerPreviewPane>().Instance.OnProtocolSelected.InvokeAsync("MapServer"));

        page.WaitForAssertion(() =>
        {
            var pane = page.FindComponent<LayerPreviewPane>().Instance;
            Assert.Equal("zeta", pane.Layer?.ServiceName);
            Assert.Equal("zeta", pane.Selection?.ServiceName);
            Assert.Equal("/rest/services/zeta/MapServer", pane.Selection?.Route);
            Assert.Equal(1, pane.Layer?.LayerId);
        });
    }

    [Fact]
    public void Datasets_CatalogNamesTheStoredTableNotTheInternalId()
    {
        using var ctx = CatalogContext();
        var node = new ResourceTreeNode("77460000-0000-0000-0000-000000000001-layer-1", "parks", "Managed / honua_data.imported_parks",
            "Published", 3, "Point", []);
        var catalog = ctx.Render<LayerPreviewCatalog>(parameters => parameters.Add(p => p.Rows, new[] { new LayerPreviewCatalog.Row(node, "Point") }));

        var name = catalog.Find("[data-catalog-row-name]");
        Assert.Equal("honua_data.imported_parks", name.TextContent);
        Assert.Equal(node.ResourceId, name.GetAttribute("title"));
        Assert.DoesNotContain(node.ResourceId, catalog.Find("tbody").TextContent);
    }

    [Fact]
    public void Datasets_ListsAnUnpublishedTableWhoseNameAPublishedLayerElsewhereUses()
    {
        var (context, _) = CreateContext(new ConsoleV4Options { Enabled = true }, new DatasetDataSource(
            connections: [Connection("conn-a"), Connection("conn-b")],
            layers:
            [
                new(1, "roads", "LineString", "conn-a-layer-1", "roads") { ConnectionId = "conn-a", Schema = "transport", Table = "roads" }
            ]));
        using var ctx = context;
        ctx.Services.AddSingleton<IServiceLayerPublishOperation>(new RoadsInTwoSchemas());

        var page = ctx.Render<OperateDataPage>();

        page.WaitForAssertion(() => Assert.Equal(
            ["conn-a archive.roads", "conn-b transport.roads", "conn-b archive.roads"],
            page.FindAll("[data-unpublished-table]").Select(row =>
                $"{row.QuerySelectorAll("td")[1].TextContent} {row.GetAttribute("data-unpublished-table")}")));
    }

    [Theory]
    [InlineData("mixed_features", "mixed_features__honua_pt", "Point")]
    [InlineData("mixed_features", "mixed_features__honua_ln", "LineString")]
    [InlineData("mixed_features", "mixed_features__honua_pg", "Polygon")]
    public void Datasets_TreatsTablePublishedThroughGeometryFamilyViewAsPublished(
        string tableName, string viewName, string geometryType)
    {
        var (context, _) = CreateContext(new ConsoleV4Options { Enabled = true }, new DatasetDataSource(
            connections: [Connection("conn-a")],
            layers:
            [
                new(1, viewName, geometryType, "conn-a-layer-1", viewName)
                {
                    ConnectionId = "conn-a", Schema = "public", Table = viewName
                }
            ]));
        using var ctx = context;
        ctx.Services.AddSingleton<IServiceLayerPublishOperation>(new FixedTables(
        [
            new() { Schema = "public", Table = tableName },
            new() { Schema = "public", Table = "other_table" },
            new() { Schema = "archive", Table = tableName },
        ]));

        var page = ctx.Render<OperateDataPage>();

        page.WaitForAssertion(() => Assert.Equal(
            ["public.other_table", $"archive.{tableName}"],
            page.FindAll("[data-unpublished-table]").Select(row => row.GetAttribute("data-unpublished-table"))));
    }

    [Fact]
    public void Datasets_TreatsLongTablePublishedThroughTruncatedGeometryFamilyViewAsPublished()
    {
        var longTable = "imported_very_long_mixed_geometry_dataset_name_exceeding_identifier_limit";
        var truncatedView = longTable[..53] + "__honua_pg";
        var (context, _) = CreateContext(new ConsoleV4Options { Enabled = true }, new DatasetDataSource(
            connections: [Connection("conn-a")],
            layers:
            [
                new(1, "long_layer", "Polygon", "conn-a-layer-1", "long_layer")
                {
                    ConnectionId = "conn-a", Schema = "public", Table = truncatedView
                }
            ]));
        using var ctx = context;
        ctx.Services.AddSingleton<IServiceLayerPublishOperation>(new FixedTables(
        [
            new() { Schema = "public", Table = longTable },
            new() { Schema = "public", Table = "unrelated_table" },
        ]));

        var page = ctx.Render<OperateDataPage>();

        page.WaitForAssertion(() => Assert.Equal(
            ["public.unrelated_table"],
            page.FindAll("[data-unpublished-table]").Select(row => row.GetAttribute("data-unpublished-table"))));
    }

    [Fact]
    public void Datasets_KeepsTableUnpublishedWhenLayerUsesNonGeometryFamilySuffix()
    {
        var (context, _) = CreateContext(new ConsoleV4Options { Enabled = true }, new DatasetDataSource(
            connections: [Connection("conn-a")],
            layers:
            [
                new(1, "mixed_features_copy", "Polygon", "conn-a-layer-1", "mixed_features_copy")
                {
                    ConnectionId = "conn-a", Schema = "public", Table = "mixed_features__honua_other"
                }
            ]));
        using var ctx = context;
        ctx.Services.AddSingleton<IServiceLayerPublishOperation>(new FixedTables(
        [
            new() { Schema = "public", Table = "mixed_features" },
        ]));

        var page = ctx.Render<OperateDataPage>();

        page.WaitForAssertion(() => Assert.Equal(
            ["public.mixed_features"],
            page.FindAll("[data-unpublished-table]").Select(row => row.GetAttribute("data-unpublished-table"))));
    }

    private sealed class FixedTables(IReadOnlyList<ServiceLayerPublishTable> tables) : IServiceLayerPublishOperation
    {
        public Task<ServiceLayerTableList> ListTablesAsync(string connectionId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ServiceLayerTableList(tables));

        public Task<ServiceLayerPublishResult> PublishAsync(ServiceLayerPublishCommand command, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private static OperateConnectionSummary Connection(string id) => new(id, id, "postgis", "honua.db", "svc", "Connected", "just now", null);

    private sealed class UnanalyzedRowEstimates : IServiceLayerPublishOperation
    {
        public Task<ServiceLayerTableList> ListTablesAsync(string connectionId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ServiceLayerTableList(
            [
                new() { Schema = "public", Table = "unknown_rows", EstimatedRows = null },
                new() { Schema = "public", Table = "unanalyzed", EstimatedRows = -1 },
                new() { Schema = "public", Table = "empty_table", EstimatedRows = 0 },
                new() { Schema = "public", Table = "counted", EstimatedRows = 1250 },
            ]));

        public Task<ServiceLayerPublishResult> PublishAsync(ServiceLayerPublishCommand command, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class RoadsInTwoSchemas : IServiceLayerPublishOperation
    {
        public Task<ServiceLayerTableList> ListTablesAsync(string connectionId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ServiceLayerTableList(
                [new() { Schema = "transport", Table = "roads" }, new() { Schema = "archive", Table = "roads" }]));

        public Task<ServiceLayerPublishResult> PublishAsync(ServiceLayerPublishCommand command, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class SharedResourceDataSource : IOperateTransitionDataSource
    {
        private readonly DatasetDataSource _inner = new();
        public async Task<OperateTransitionWorkspace> GetWorkspaceAsync(CancellationToken cancellationToken = default)
        {
            var workspace = await _inner.GetWorkspaceAsync(cancellationToken);
            var service = workspace.Services[0];
            return workspace with
            {
                Services = [
                service with { Name = "alpha", ServiceType = "FeatureServer" },
                service with { Name = "zeta", ServiceType = "MapServer" }
            ]
            };
        }
        public Task<OperateConnectionSummary?> FindConnectionAsync(string connectionId, CancellationToken cancellationToken = default) => _inner.FindConnectionAsync(connectionId, cancellationToken);
        public Task<OperateResourceEditPreview?> FindResourceEditAsync(string resourceId, CancellationToken cancellationToken = default) => _inner.FindResourceEditAsync(resourceId, cancellationToken);
        public Task<OperateServiceDetail?> FindServiceAsync(string serviceName, CancellationToken cancellationToken = default) => _inner.FindServiceAsync(serviceName, cancellationToken);
    }

    private static BunitContext CatalogContext()
    {
        var ctx = new BunitContext();
        ctx.Services.AddSingleton<NavigationManager>(new MountedNavigationManager("/console/", "operate/data"));
        return ctx;
    }

    private static LayerPreviewCatalog.Row[] CatalogRows(int count) => Enumerable.Range(1, count)
        .Select(index => new LayerPreviewCatalog.Row(
            new ResourceTreeNode($"layer-{index:00}", $"Layer {index:00}", "file", "Running", 0, null,
                [new PublicationTreeNode("ogc-features", "OGC API Features", true, $"/ogc/features/collections/layer-{index:00}")]),
            index % 2 == 0 ? "Point" : "Polygon"))
        .ToArray();

    private static (BunitContext Context, ConsoleAgentContextRegistry Registry) CreateContext(
        ConsoleV4Options options, DatasetDataSource? dataSource = null)
    {
        var ctx = new BunitContext();
        ctx.AddConsoleNotifications();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        var registry = new ConsoleAgentContextRegistry();
        ctx.Services.AddSingleton(registry);
        ctx.Services.AddSingleton(options);
        ctx.Services.AddSingleton<NavigationManager>(new MountedNavigationManager("/console/", "operate/data"));
        ctx.Services.AddSingleton<IOperateTransitionDataSource>(dataSource ?? new DatasetDataSource());
        return (ctx, registry);
    }

}
