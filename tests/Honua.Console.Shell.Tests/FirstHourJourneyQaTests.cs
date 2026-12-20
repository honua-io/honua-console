using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Components.Operate;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Tests;

public sealed class FirstHourJourneyQaTests
{
    [Fact]
    public void UnconfirmedOperationsEmailIsASetupTaskAndDoesNotDegradeHealth()
    {
        var response = new OpsFindingsListResponse
        {
            Findings =
            [
                new OpsFindingResponse
                {
                    Id = "finding-email-1",
                    Rule = OpsFindingsMapper.AlertSubscriptionRule,
                    Severity = "critical",
                    Title = "Operations email not confirmed: alerts are going nowhere",
                    Explanation = "The operations email address has not confirmed its subscription. Open the confirmation email sent to that address and click its link, or ask an administrator to resend it.",
                    DetectedAt = DateTimeOffset.UtcNow,
                }
            ]
        };

        var mapped = OpsFindingsMapper.Map(response);
        var finding = Assert.Single(mapped);
        Assert.True(finding.IsSetupTask);
        Assert.False(finding.IsOpen);
        Assert.Equal("Setup task", finding.SeverityLabel);
        Assert.DoesNotContain("ask an administrator to resend it", finding.Explanation, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, OpsFindingsMapper.CountOpen(mapped));
        Assert.Equal(1, OpsFindingsMapper.CountSetupTasks(mapped));

        var overall = OpsFindingsMapper.WithOpenFindings(new OperateStatus("healthy", "All checks healthy."), OpsFindingsMapper.CountOpen(mapped));
        Assert.Equal("healthy", overall.State);
    }

    [Fact]
    public void NavigationIncludesAuthorStylesAndHidesUnconfiguredSupportAndReleases()
    {
        var authorGroup = ConsoleNavigation.Groups.Single(g => g.Name == "Author");
        Assert.Contains(authorGroup.Destinations, d => d.Path == "/studio/styles" && d.Label == "Styles");

        var services = new ServiceCollection();
        services.AddSingleton<IConsoleSupportPortalClient, UnsupportedConsoleSupportPortalClient>();
        using var provider = services.BuildServiceProvider();

        var config = new ConfigurationBuilder().Build();
        var capabilities = ConsoleCapabilityManifest.FromConfigurationList(null);
        var mode = new ConfiguredConsoleProductMode(ConsoleProductMode.Full);

        var visible = ConsoleNavigation.VisibleGroups(
            mode,
            capabilities,
            ConsoleNavigation.EnabledGroups(new CatalogAdminOptions(), config, provider));

        var allPaths = visible.SelectMany(g => g.Destinations).Select(d => d.Path).ToArray();
        Assert.Contains("/studio/styles", allPaths);
        Assert.DoesNotContain("/studio", allPaths);
        Assert.DoesNotContain("/operate/releases", allPaths);
        Assert.DoesNotContain("/operate/support", allPaths);
    }

    [Fact]
    public void ImportWarningFormatterReplacesSourceSridApiCopy()
    {
        const string serverWarning =
            "No coordinate system was declared, so the coordinates were read as WGS 84 longitude/latitude (EPSG:4326). "
            + "If they are in another coordinate system, import again with sourceSrid set to its EPSG code.";

        var formatted = HonuaServerConsoleFileImportOperation.FormatWarning(serverWarning);

        Assert.DoesNotContain("sourceSrid", formatted, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Source coordinate system picker", formatted, StringComparison.Ordinal);
    }

    [Fact]
    public void DiscoveryMetadataEditorDeduplicatesAffectedLayersByServiceAndIdentifier()
    {
        using var ctx = new BunitContext();
        ctx.Services.AddSingleton<IHonuaDiscoveryMetadataClient>(new DuplicatePublicationDiscoveryClient());

        var editor = ctx.Render<DiscoveryMetadataEditor>(p => p
            .Add(c => c.Address, DiscoveryMetadataAddress.ForLayer(1)));

        editor.WaitForAssertion(() => Assert.Single(editor.FindAll("[data-discovery-impact] li")));
        Assert.Contains("transport / roads", editor.Find("[data-discovery-impact] li").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void CatalogMapsFilterShowsStudioMapsGuidanceInsteadOfEmptyCatalogClaim()
    {
        using var ctx = new BunitContext();
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        ctx.Services.AddSingleton<IConsoleCapabilityManifest>(ConsoleCapabilityManifest.FromConfigurationList(ConsoleCapabilityKeys.PersistentCatalog));
        ctx.Services.AddSingleton<IConsoleCatalogClient>(new EmptyCatalogClient());
        ctx.Services.AddSingleton<IConsoleCatalogReadContextResolver>(new SignedInCatalogReadContextResolver());
        ctx.Services.AddSingleton<IOperateTransitionDataSource>(InMemoryOperateTransitionDataSource.CreateSeeded());
        ctx.Services.GetRequiredService<NavigationManager>().NavigateTo("/catalog?type=map");

        var page = ctx.Render<CatalogPage>();

        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("[data-catalog-maps-empty]")));
        Assert.DoesNotContain("Nothing has been published to the catalog yet", page.Markup, StringComparison.Ordinal);
        Assert.Equal("/operate/publishing", page.Find("[data-catalog-maps-empty] a").GetAttribute("href"));
    }

    [Fact]
    public void OperateDataPageListsUnpublishedTablesWithPublishAction()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        ctx.Services.AddSingleton<ConsoleAgentContextRegistry>();
        ctx.Services.AddSingleton<IOperateTransitionDataSource>(InMemoryOperateTransitionDataSource.CreateSeeded());
        ctx.Services.AddSingleton<IServiceLayerPublishOperation>(new FakePublishOperation());

        var page = ctx.Render<OperateDataPage>();

        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("[data-unpublished-tables]")));
        var rows = page.FindAll("[data-unpublished-table]");
        Assert.NotEmpty(rows);
        Assert.All(rows, row =>
        {
            Assert.Equal("public.imported_points", row.GetAttribute("data-unpublished-table"));
            Assert.Contains("/operate/publishing/quick?", row.QuerySelector("[data-unpublished-table-publish]")!.GetAttribute("href"));
        });
    }

    [Fact]
    public void OperateLayerStylePageResolvesPointGeometryFromLayersDataSource()
    {
        using var ctx = new BunitContext();
        ctx.Services.AddSingleton<IConsoleNotificationService, ConsoleNotificationService>();
        ctx.Services.AddSingleton<ConsoleAgentContextRegistry>();
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        ctx.Services.AddSingleton<IOperateTransitionDataSource>(new PointLayerDataSource());
        ctx.Services.AddSingleton<IOperateLayerStyleOverrideDataSource>(new SingleLayerStyleOverrideSource());
        ctx.Services.AddSingleton<IStudioMapStyleCatalogDataSource>(new UnsupportedStudioMapStyleCatalogDataSource());

        var page = ctx.Render<OperateLayerStylePage>(p => p.Add(c => c.ResourceId, "stations"));

        page.WaitForAssertion(() => Assert.Contains("Point", page.Markup, StringComparison.Ordinal));
        Assert.Equal("/studio/styles", page.Find("[data-studio-styles-link]").GetAttribute("href"));
    }

    [Fact]
    public void DataToPublishFlowCanEnterStyleStepDirectlyFromPublishedResource()
    {
        using var ctx = new BunitContext();
        ctx.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        ctx.Services.AddSingleton<IConsoleFileImportOperation>(new UnsupportedConsoleFileImportOperation());
        ctx.Services.AddSingleton<IOperateTransitionDataSource>(new PointLayerDataSource());
        ctx.Services.AddSingleton<IServiceConfigurationOperation>(new OperateTransitionDataSourceTests.BoundServiceConfiguration());
        ctx.Services.AddSingleton<IStudioMapStyleCatalogDataSource>(new UnsupportedStudioMapStyleCatalogDataSource());

        var flow = ctx.Render<DataToPublishFlow>(p => p
            .Add(c => c.InitialResource, "42")
            .Add(c => c.InitialStep, "style"));

        flow.WaitForAssertion(() => Assert.NotEmpty(flow.FindAll("[data-step-body='Style']")));
    }

    private sealed class DuplicatePublicationDiscoveryClient : IHonuaDiscoveryMetadataClient
    {
        public Task<HonuaAdminEndpointResult<DiscoveryMetadataResponse>> ReadDiscoveryAsync(
            DiscoveryMetadataAddress address, CancellationToken cancellationToken = default) =>
            Task.FromResult(new HonuaAdminEndpointResult<DiscoveryMetadataResponse>(new DiscoveryMetadataResponse
            {
                EntityId = "res-1",
                Etag = "\"etag-1\"",
                AffectedPublications =
                [
                    new("pub-fs", "transport", "roads"),
                    new("pub-ogc", "transport", "roads"),
                ]
            }, null));

        public Task<HonuaAdminEndpointResult<DiscoveryMetadataResponse>> UpdateDiscoveryAsync(
            DiscoveryMetadataAddress address, DiscoveryMetadataUpdateRequest request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class EmptyCatalogClient : IConsoleCatalogClient
    {
        public Task<CatalogSearchResult> SearchAsync(CatalogListRequest request, CatalogReadContext context, CancellationToken cancellationToken = default) =>
            Task.FromResult(new CatalogSearchResult([], new Dictionary<string, int>(), request));

        public Task<CatalogItemReadResult> GetCatalogItemAsync(string idOrSlug, CatalogReadContext context, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<CatalogItemReadResult> GetOpenDataItemAsync(string idOrSlug, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<CatalogSearchResult> ListOpenDataItemsAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<MapReadResult> GetMapAsync(string mapId, CatalogReadContext context, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<MapReadResult> GetDraftMapAsync(string sourceItemId, CatalogReadContext context, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<MapReadResult> AuthorizeEmbedAsync(string mapId, EmbedRouteOptions options, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class SignedInCatalogReadContextResolver : IConsoleCatalogReadContextResolver
    {
        public Task<CatalogReadContext> ResolveAsync(string? publicLinkToken = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(CatalogReadContext.Authenticated);
    }

    private sealed class FakePublishOperation : IServiceLayerPublishOperation
    {
        public Task<IReadOnlyList<ServiceLayerPublishTable>> ListTablesAsync(string connectionId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ServiceLayerPublishTable>>(
            [
                new ServiceLayerPublishTable
                {
                    Schema = "public",
                    Table = "imported_points",
                    GeometryColumn = "geom",
                    GeometryType = "Point",
                    Srid = 4326,
                    Columns = ["id", "name"],
                    EstimatedRows = 25,
                }
            ]);

        public Task<ServiceLayerPublishResult> PublishAsync(ServiceLayerPublishCommand command, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ServiceLayerPublishResult> ReadPublishJobAsync(ServiceLayerPublishResult pending, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class PointLayerDataSource : IOperateTransitionDataSource
    {
        private static readonly OperateServicesView Layers = new(
            [
                new OperateServiceDetail(
                    "transit", "Transit", "FeatureServer", "Active", "honua-server",
                    [new OperateServiceLayer(42, "stations", "Point", "stations", "Transit stations")],
                    [],
                    [])
            ],
            []);

        public Task<OperateTransitionWorkspace> GetWorkspaceAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new OperateTransitionWorkspace([], [], Layers.Services, [], []));

        public Task<OperateConnectionSummary?> FindConnectionAsync(string connectionId, CancellationToken cancellationToken = default) =>
            Task.FromResult<OperateConnectionSummary?>(null);

        public Task<OperateResourceEditPreview?> FindResourceEditAsync(string resourceId, CancellationToken cancellationToken = default) =>
            Task.FromResult<OperateResourceEditPreview?>(null);

        public Task<OperateServiceDetail?> FindServiceAsync(string serviceName, CancellationToken cancellationToken = default) =>
            Task.FromResult(Layers.Services.FirstOrDefault(s => string.Equals(s.Name, serviceName, StringComparison.OrdinalIgnoreCase)));
    }

    private sealed class SingleLayerStyleOverrideSource : IOperateLayerStyleOverrideDataSource
    {
        public Task<OperateLayerStyleOverrideView> GetOverridesAsync(string resourceId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new OperateLayerStyleOverrideView(
                resourceId,
                [new OperateLayerStyleOverride("42", "transit", "Transit stations")])
            {
                LayerId = 42,
                CanonicalResourceId = "stations",
                GeometryType = "Point"
            });

        public Task<OperateLayerStyleOverrideSaveResult> SaveOverrideAsync(OperateLayerStyleOverrideEdit edit, CancellationToken cancellationToken = default) =>
            Task.FromResult(new OperateLayerStyleOverrideSaveResult(true));
    }
}
