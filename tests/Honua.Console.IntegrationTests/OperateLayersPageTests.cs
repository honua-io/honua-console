using Bunit;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed class OperateLayersPageTests
{
    [Theory]
    [InlineData(true, "/")]
    [InlineData(true, "/console/")]
    public void LayersRetainExposureAndResolveCanonicalAgentLinks(bool enabled, string mount)
    {
        using var context = new BunitContext();
        context.Services.AddSingleton<Microsoft.AspNetCore.Components.NavigationManager>(new MountedNavigationManager(mount));
        context.Services.AddSingleton(new ConsoleV4Options { Enabled = enabled });
        context.Services.AddSingleton<ConsoleAgentContextRegistry>();
        var layer = new OperateServiceLayer(42, "Parcels", "Polygon", "connection-1-layer-42", "Parcels dataset") { ServiceLayerIndex = new(0) };
        var service = new OperateServiceDetail("cadastre", "Cadastre", "FeatureServer", "Ready", "honua-server", [layer], [], []);
        context.Services.AddSingleton<IOperateTransitionDataSource>(new FixedServicesDataSource(service));
        var page = context.Render<OperateLayersPage>();
        Assert.Equal("Layers", page.Find("h1").TextContent);
        Assert.Equal(enabled ? 1 : 0, page.FindAll(".console-page-heading-v4").Count);
        var row = page.Find("[data-layer-id='42'][data-service-id='cadastre']");
        Assert.Contains("Parcels", row.TextContent);
        Assert.Contains("Polygon", row.TextContent);
        Assert.NotNull(row.QuerySelector($"a[href='{mount}operate/services/cadastre/settings']"));
        Assert.NotNull(row.QuerySelector($"a[href='{mount}operate/resources/connection-1-layer-42']"));
        var registry = context.Services.GetRequiredService<ConsoleAgentContextRegistry>();
        Assert.Equal(enabled ? "/operate/layers" : "/", registry.Current.Route);
        if (enabled)
        {
            var entity = Assert.Single(registry.Current.Entities);
            Assert.Equal(ConsoleAgentEntityKind.Layer, entity.Kind);
            Assert.Equal("42", entity.Id);
            Assert.Equal("connection-1-layer-42", entity.ResourceId);
            Assert.Equal("/operate/layers/connection-1-layer-42", ConsoleAgentRoutes.ForEntity(entity));
            Assert.Equal(2, row.QuerySelectorAll($"a[href='{mount}operate/layers/connection-1-layer-42']").Length);
            Assert.NotNull(row.QuerySelector("a[aria-label='Export Parcels']"));
            Assert.Equal("1 layer across 1 service. Open a layer as a map, or export its data.", page.Find("[data-layers-summary]").TextContent);
            if (mount == "/console/") CatalogAdminPreview.Capture("data-layers", page.Markup);
        }
        else Assert.Empty(registry.Current.Entities);
    }

    [Fact]
    public void LayersPage_EmptyListOffersAddDataActionAndAccurateSummary()
    {
        using var context = new BunitContext();
        context.Services.AddSingleton<Microsoft.AspNetCore.Components.NavigationManager>(new MountedNavigationManager("/console/"));
        context.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        context.Services.AddSingleton<ConsoleAgentContextRegistry>();
        context.Services.AddSingleton<IOperateTransitionDataSource>(new FixedServicesDataSource());

        var page = context.Render<OperateLayersPage>();

        Assert.Contains("0 layers across 0 services.", page.Find("[data-layers-summary]").TextContent);
        Assert.DoesNotContain("Open a layer as a map", page.Find("[data-layers-summary]").TextContent);
        var cta = page.Find(".console-state-empty a.console-button-link");
        Assert.Equal("/console/operate/data/new", cta.GetAttribute("href"));
        Assert.Equal("Add data", cta.TextContent);
    }

    [Fact]
    public void LayersPage_AfterReadFailure_ShowsConnectionNoticeAndRetries()
    {
        using var context = new BunitContext();
        context.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        context.Services.AddSingleton<ConsoleAgentContextRegistry>();
        var attempts = 0;
        context.Services.AddSingleton<IOperateTransitionDataSource>(new FlakyLayersDataSource(() =>
            ++attempts == 1
                ? Task.FromException<OperateServicesView>(new HttpRequestException("private backend trace"))
                : Task.FromResult(new OperateServicesView([], []))));

        var page = context.Render<OperateLayersPage>();

        Assert.Contains("Could not read layers", page.Find("[data-connection-notice]").TextContent);
        Assert.DoesNotContain("private backend trace", page.Markup);
        Assert.Empty(page.FindAll(".console-state-empty"));
        page.Find("[data-connection-notice] button").Click();

        Assert.Equal(2, attempts);
        Assert.Empty(page.FindAll("[data-connection-notice]"));
        Assert.Single(page.FindAll(".console-state-empty"));
    }

    private sealed class FlakyLayersDataSource(Func<Task<OperateServicesView>> load) : IOperateTransitionDataSource
    {
        public Task<OperateServicesView> GetLayersViewAsync(CancellationToken cancellationToken = default) => load();
        public Task<OperateTransitionWorkspace> GetWorkspaceAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<OperateConnectionSummary?> FindConnectionAsync(string connectionId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<OperateResourceEditPreview?> FindResourceEditAsync(string datasetId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<OperateServiceDetail?> FindServiceAsync(string serviceName, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}

