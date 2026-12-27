using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Components.Operate;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Tests;

public sealed class LayerWorkbenchTabTests
{
    private const string ResourceId = "conn-maui-layer-5";

    private static readonly OperateServiceLayer MauiParcels =
        new(5, "Maui Parcels", "Polygon", ResourceId, "maui_parcels", [-156.69, 20.57, -155.98, 21.03])
        {
            ServiceLayerIndex = new ServiceLayerIndex(0),
            Srid = 4326,
            ConnectionId = "conn-maui",
            ConnectionName = "maui-postgis",
            Schema = "public",
            Table = "maui_parcels",
            Description = "County of Maui tax parcels."
        };

    private static readonly OperateServiceLayer MauiOwners =
        new(6, "Maui Owners", "None", "conn-maui-layer-6", "maui_owners")
        {
            ConnectionId = "conn-maui",
            ConnectionName = "maui-postgis",
            Schema = "public",
            Table = "maui_owners"
        };

    private static readonly OperateServiceDetail PlanningService =
        new(
            "Maui_Parcels",
            "Maui Parcels Service",
            "FeatureServer",
            "Running",
            "Owned by honua-server.",
            [MauiParcels, MauiOwners],
            [],
            [
                new("FeatureServer", "https://localhost:8787/rest/services/Planning/Maui_Parcels/FeatureServer", "Exposed"),
                new("MapServer", "https://localhost:8787/rest/services/Planning/Maui_Parcels/MapServer", "Exposed"),
                new("OgcFeatures", "https://localhost:8787/ogc/features", "Exposed"),
                new("Grpc", null, "gRPC / gRPC-Web · geospatial.v1.FeatureService")
            ])
        {
            FolderId = "folder-planning",
            FolderName = "Planning"
        };

    [Fact]
    public void V4Workbench_RendersPersistentHeaderFiveTabsAndCleanOverviewByDefault()
    {
        using var ctx = CreateContext();
        var page = RenderPage(ctx);

        // Persistent compact header with summary + right-aligned quick actions
        Assert.Equal("Maui Parcels", page.Find("h1").TextContent.Trim());
        Assert.NotNull(page.Find("[data-layer-summary]"));
        Assert.Equal("/operate/services/Maui_Parcels/settings", page.Find("[data-layer-view-service-link]").GetAttribute("href"));
        Assert.Contains("/operate/exports/new", page.Find("[data-layer-export-link]").GetAttribute("href"), StringComparison.Ordinal);

        // 5 horizontal workbench tabs
        var tabs = page.FindAll("[role='tab']");
        Assert.Equal(5, tabs.Count);
        Assert.Equal(
            ["Overview & Preview", "Fields & Filter", "Style & Popups", "Settings & Editing", "Relationships"],
            tabs.Select(tab => tab.TextContent.Trim()).ToArray());
        Assert.Equal("true", tabs[0].GetAttribute("aria-selected"));
        Assert.All(tabs.Skip(1), tab => Assert.Equal("false", tab.GetAttribute("aria-selected")));

        // Overview panel is visible with preview, ?f=pjson browser links, and clean Administration card
        var overviewPanel = page.Find("[data-layer-tab-panel='overview']");
        Assert.False(overviewPanel.HasAttribute("hidden"));
        Assert.NotNull(overviewPanel.QuerySelector("[data-layer-preview]"));
        Assert.Equal(4, overviewPanel.QuerySelectorAll("[data-layer-style-link], [data-layer-relationships-link], [data-layer-filter-link], [data-layer-metadata-link]").Length);

        var endpoints = page.FindAll("[data-layer-endpoint]");
        Assert.Equal(4, endpoints.Count);
        Assert.Equal(
            "https://localhost:8787/rest/services/Planning/Maui_Parcels/FeatureServer?f=pjson",
            endpoints[0].QuerySelector("a")!.GetAttribute("href"));
        Assert.Equal(
            "https://localhost:8787/rest/services/Planning/Maui_Parcels/MapServer?f=pjson",
            endpoints[1].QuerySelector("a")!.GetAttribute("href"));
        Assert.Equal(
            "https://localhost:8787/ogc/features",
            endpoints[2].QuerySelector("a")!.GetAttribute("href"));
        Assert.Null(endpoints[3].QuerySelector("a"));
    }

    [Fact]
    public void V4Workbench_ClickingTabsSwitchesPanelsMountsComponentsAndSyncsQueryParameter()
    {
        using var ctx = CreateContext();
        var navigation = ctx.Services.GetRequiredService<NavigationManager>();
        var page = RenderPage(ctx);

        SelectTabAndAssertMounted<LayerFieldsAndFilterPanel>(page, navigation, "fields");
        Assert.True(page.Find("[data-layer-tab-panel='overview']").HasAttribute("hidden"));

        SelectTabAndAssertMounted<LayerStyleBuilderPanel>(page, navigation, "style");
        SelectTabAndAssertMounted<LayerSettingsPanel>(page, navigation, "settings");
        SelectTabAndAssertMounted<LayerRelationshipsPanel>(page, navigation, "relationships");

        page.Find("#layer-overview-tab").Click();
        Assert.Equal("true", page.Find("#layer-overview-tab").GetAttribute("aria-selected"));
        Assert.False(page.Find("[data-layer-tab-panel='overview']").HasAttribute("hidden"));
        Assert.DoesNotContain("tab=", navigation.Uri, StringComparison.Ordinal);
    }

    private static void SelectTabAndAssertMounted<TPanel>(
        IRenderedComponent<OperateLayerDetailPage> page,
        NavigationManager navigation,
        string slug)
        where TPanel : IComponent
    {
        var tabId = $"#layer-{slug}-tab";
        page.Find(tabId).Click();
        Assert.Equal("true", page.Find(tabId).GetAttribute("aria-selected"));
        Assert.False(page.Find($"[data-layer-tab-panel='{slug}']").HasAttribute("hidden"));
        Assert.Contains($"tab={slug}", navigation.Uri, StringComparison.Ordinal);
        Assert.NotNull(page.FindComponent<TPanel>());
    }

    [Theory]
    [InlineData("fields", "layer-fields-tab", "fields")]
    [InlineData("style", "layer-style-tab", "style")]
    [InlineData("settings", "layer-settings-tab", "settings")]
    [InlineData("relationships", "layer-relationships-tab", "relationships")]
    [InlineData("unknown-tab", "layer-overview-tab", "overview")]
    public void V4Workbench_HonorsInitialTabQueryParameter(string queryTab, string expectedTabId, string expectedPanelSlug)
    {
        using var ctx = CreateContext();
        var navigation = ctx.Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo(navigation.GetUriWithQueryParameter("tab", queryTab));

        var page = ctx.Render<OperateLayerDetailPage>(parameters => parameters
            .Add(component => component.ResourceId, ResourceId));

        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-layer-workbench]")));

        Assert.Equal("true", page.Find($"#{expectedTabId}").GetAttribute("aria-selected"));
        Assert.False(page.Find($"[data-layer-tab-panel='{expectedPanelSlug}']").HasAttribute("hidden"));
    }

    [Fact]
    public void LayerOverviewV4_UsesBrowserHrefForGeoServicesAndOmitsBuriedToolDump()
    {
        using var ctx = CreateContext();
        var exposure = new OperateLayerExposure(PlanningService, MauiParcels);

        var overview = ctx.Render<LayerOverviewV4>(parameters => parameters
            .Add(component => component.Exposures, [exposure]));

        var links = overview.FindAll("[data-layer-endpoint] > a");
        Assert.Equal(3, links.Count);
        Assert.Equal("https://localhost:8787/rest/services/Planning/Maui_Parcels/FeatureServer?f=pjson", links[0].GetAttribute("href"));
        Assert.Equal("https://localhost:8787/rest/services/Planning/Maui_Parcels/MapServer?f=pjson", links[1].GetAttribute("href"));
        Assert.Equal("https://localhost:8787/ogc/features", links[2].GetAttribute("href"));

        // Canonical URL remains in <code> without ?f=pjson
        var displayedCodes = overview.FindAll("[data-layer-endpoint] code").Select(node => node.TextContent).ToArray();
        Assert.Equal("https://localhost:8787/rest/services/Planning/Maui_Parcels/FeatureServer", displayedCodes[0]);

        // Export action available by default, and no buried tool links
        Assert.NotNull(overview.Find("[data-layer-admin-export-link]"));
        Assert.Empty(overview.FindAll("[data-layer-style-link], [data-layer-relationships-link], [data-layer-filter-link], [data-layer-metadata-link]"));
    }

    private const string ServicePolicyOnly =
        "This is the service policy only. Layer policies, role grants, shared groups, API key permissions and administrator or editor roles also decide who can read or edit.";

    [Fact]
    public void LayerOverviewV4_StatesTheServicePolicyAndListsOnlyProtocolsForAVectorLayer()
    {
        using var ctx = CreateContext();
        var signedIn = PlanningService with
        {
            AnonymousRead = false,
            Endpoints =
            [
                .. PlanningService.Endpoints,
                new("ImageServer", "https://localhost:8787/rest/services/Planning/Maui_Parcels/ImageServer", "Exposed"),
                new("GPServer", "https://localhost:8787/rest/services/Planning/Maui_Parcels/GPServer", "Exposed"),
                new("Wcs", "https://localhost:8787/rest/services/Planning/Maui_Parcels/ImageServer/WCS", "Exposed"),
                new("OGC-API-Coverages", "https://localhost:8787/ogc/coverages", "Exposed"),
            ]
        };

        var overview = ctx.Render<LayerOverviewV4>(parameters => parameters
            .Add(component => component.Exposures, [new OperateLayerExposure(signedIn, MauiParcels)]));

        Assert.DoesNotContain("Public URLs", overview.Markup, StringComparison.Ordinal);
        Assert.Equal($"Service policy: anonymous reading is off. {ServicePolicyOnly}", overview.Find("[data-layer-endpoint-access]").TextContent);
        var protocols = overview.FindAll("[data-layer-endpoint]").Select(item => item.GetAttribute("data-layer-endpoint")!).ToArray();
        Assert.Equal(["FeatureServer", "MapServer", "OgcFeatures", "Grpc"], protocols);
    }

    [Theory]
    [InlineData("on", "Service policy: anonymous reading is on.")]
    [InlineData("off, off", "Service policy: anonymous reading is off.")]
    [InlineData("on, off", "The service policies differ. Open each service's settings to check.")]
    [InlineData("on, unreported, off", "The service policies differ. Open each service's settings to check.")]
    [InlineData("on, unreported", "At least one service has no service policy, or its settings were not read. Open each service's settings to check.")]
    [InlineData("unreported, off", "At least one service has no service policy, or its settings were not read. Open each service's settings to check.")]
    public void LayerOverviewV4_StatesWhatIsKnownOfTheServicePolicies(string policies, string expected)
    {
        using var ctx = CreateContext();

        var overview = RenderOverview(ctx, policies);

        Assert.Equal($"{expected} {ServicePolicyOnly}", overview.Find("[data-layer-endpoint-access]").TextContent);
    }

    [Fact]
    public void LayerOverviewV4_StatesNothingWhenNoServicePolicyIsReported()
    {
        using var ctx = CreateContext();

        Assert.Empty(RenderOverview(ctx, "unreported, unreported").FindAll("[data-layer-endpoint-access]"));
    }

    private static IRenderedComponent<LayerOverviewV4> RenderOverview(BunitContext ctx, string policies)
    {
        var exposures = policies.Split(", ").Select(policy => new OperateLayerExposure(
            PlanningService with { AnonymousRead = policy == "unreported" ? null : policy == "on" }, MauiParcels)).ToArray();
        return ctx.Render<LayerOverviewV4>(parameters => parameters.Add(component => component.Exposures, exposures));
    }

    [Fact]
    public void LayerOverviewV4_ShowsPasteReadyQgisTileTemplatesForTheLayer()
    {
        using var ctx = CreateContext();
        var tiled = PlanningService with
        {
            Endpoints = [.. PlanningService.Endpoints, new("OGC-API-Tiles", "https://localhost:8787/ogc/tiles", "Exposed")]
        };

        var overview = ctx.Render<LayerOverviewV4>(parameters => parameters
            .Add(component => component.Exposures, [new OperateLayerExposure(tiled, MauiParcels)]));

        var tiles = overview.Find("[data-layer-endpoint='OGC-API-Tiles']");
        Assert.Equal("https://localhost:8787/ogc/tiles/collections/5/tiles/WebMercatorQuad/{z}/{y}/{x}?f=mvt",
            tiles.QuerySelector("[data-layer-tile-template='mvt'] code")!.TextContent);
        Assert.Equal("https://localhost:8787/ogc/tiles/collections/5/tiles/WebMercatorQuad/{z}/{y}/{x}?f=png",
            tiles.QuerySelector("[data-layer-tile-template='png'] code")!.TextContent);
        Assert.Contains("Vector Tiles > New Generic Connection", tiles.TextContent, StringComparison.Ordinal);
        Assert.Empty(overview.FindAll("[data-layer-endpoint='OgcFeatures'] [data-layer-tile-templates]"));
    }

    [Fact]
    public void WorkbenchStylesheet_IsRegisteredInHonuaConsoleCss()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var shellWwwroot = Path.Combine(root, "src", "Honua.Console.Shell", "wwwroot");
        var mainCss = File.ReadAllText(Path.Combine(shellWwwroot, "honua-console.css"));

        Assert.Contains("@import url(\"css/operate-layer-workbench.css\");", mainCss, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(shellWwwroot, "css", "operate-layer-workbench.css")));
    }

    private static IRenderedComponent<OperateLayerDetailPage> RenderPage(BunitContext ctx)
    {
        var page = ctx.Render<OperateLayerDetailPage>(parameters => parameters
            .Add(component => component.ResourceId, ResourceId));
        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-layer-workbench]")));
        return page;
    }

    private static BunitContext CreateContext()
    {
        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        ctx.Services.AddSingleton<ConsoleAgentContextRegistry>();
        ctx.Services.AddSingleton<IConsoleNotificationService, ConsoleNotificationService>();
        ctx.Services.AddSingleton<IOperateTransitionDataSource>(new StubLayerDataSource(PlanningService));
        ctx.Services.AddSingleton<IConsoleLayerFieldsOperation>(new UnsupportedConsoleLayerFieldsOperation());
        ctx.Services.AddSingleton<IConsoleLayerFilterOperation>(new UnsupportedConsoleLayerFilterOperation());
        ctx.Services.AddSingleton<IOperateLayerStyleOverrideDataSource>(new UnsupportedOperateLayerStyleOverrideDataSource());
        ctx.Services.AddSingleton<IStudioMapStyleCatalogDataSource>(new UnsupportedStudioMapStyleCatalogDataSource());
        ctx.Services.AddSingleton<IConsoleLayerMetadataOperation>(new UnsupportedConsoleLayerMetadataOperation());
        ctx.Services.AddSingleton<IConsoleLayerRelationshipsOperation>(new UnsupportedConsoleLayerRelationshipsOperation());
        return ctx;
    }

    private sealed class StubLayerDataSource(params OperateServiceDetail[] services) : IOperateTransitionDataSource
    {
        public Task<OperateTransitionWorkspace> GetWorkspaceAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new OperateTransitionWorkspace([], [], services, [], []));

        public Task<OperateServicesView> GetLayersViewAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new OperateServicesView(services, []));

        public Task<OperateConnectionSummary?> FindConnectionAsync(string connectionId, CancellationToken cancellationToken = default) =>
            Task.FromResult<OperateConnectionSummary?>(null);

        public Task<OperateResourceEditPreview?> FindResourceEditAsync(string resourceId, CancellationToken cancellationToken = default) =>
            Task.FromResult<OperateResourceEditPreview?>(null);

        public Task<OperateServiceDetail?> FindServiceAsync(string serviceName, CancellationToken cancellationToken = default) =>
            Task.FromResult(services.FirstOrDefault(service => string.Equals(service.Name, serviceName, StringComparison.Ordinal)));
    }
}
