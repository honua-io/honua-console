using Bunit;
using Honua.Console.Shell.Components.Operate;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed class ServiceDetailV4Tests
{
    private static readonly OperateServiceDetail Emergency =
        new("emergency", "Emergency management", "FeatureServer, MapServer", "Configured", "honua-server",
            [
                new(1, "shelters", "Point", "conn-1-layer-1", "Shelters") { Srid = 4326, ConnectionId = "conn-1", ConnectionName = "county-postgis" },
                new(2, "flood-zones", "MultiPolygon", "conn-1-layer-2", "Flood zones", Enabled: false) { ConnectionId = "conn-1", ConnectionName = "county-postgis" }
            ],
            [],
            [
                new("FeatureServer", "https://server.example.test/rest/services/public-safety/emergency/FeatureServer", "Exposed"),
                new("OGC API Features", null, "Collections only")
            ])
        {
            FolderId = "folder-1",
            FolderName = "public-safety",
            Description = "Shelters and flood zones for the Emergency Operations Center."
        };

    [Fact]
    public void Header_SummarisesPathCountsAccessAndConnection()
    {
        using var ctx = CreateContext();
        var page = Render(ctx);

        var summary = page.Find("[data-service-summary]").TextContent;
        Assert.Contains("Service public-safety/emergency · 2 layers · 3 protocols · anonymous reading on", summary, StringComparison.Ordinal);
        Assert.Equal("/console/operate/connections/conn-1", page.Find("[data-service-connection] a").GetAttribute("href"));
        Assert.Single(page.FindAll("[data-service-connection]"));
        Assert.Contains("Emergency Operations Center", page.Find(".console-service-description").TextContent, StringComparison.Ordinal);
        Assert.Equal(new[] { "2", "3" }, page.FindAll("[data-tab-count]").Select(count => count.TextContent).ToArray());
        Assert.All(page.FindAll("[data-tab-count]"), count => Assert.Equal("true", count.GetAttribute("aria-hidden")));
    }

    [Fact]
    public void LayersTab_ShowsTypePathSrsEnabledAndPreview()
    {
        using var ctx = CreateContext();
        var page = Render(ctx);

        var rows = page.FindAll(".console-service-layer-table tbody tr");
        Assert.Equal(2, rows.Count);
        Assert.Equal("point", rows[0].QuerySelector("[data-icon]")!.GetAttribute("data-icon"));
        Assert.Equal("polygon", rows[1].QuerySelector("[data-icon]")!.GetAttribute("data-icon"));
        Assert.Equal("public-safety/emergency/shelters", rows[0].QuerySelector(".console-service-layer-path")!.TextContent);
        Assert.Equal("/console/operate/layers/conn-1-layer-1", rows[0].QuerySelector("th a")!.GetAttribute("href"));
        Assert.Contains("EPSG:4326", rows[0].TextContent, StringComparison.Ordinal);
        Assert.Contains("—", rows[1].TextContent, StringComparison.Ordinal);
        Assert.Contains("Disabled", rows[1].TextContent, StringComparison.Ordinal);
        Assert.NotNull(rows[0].QuerySelector("a[href='/console/operate/resources/conn-1-layer-1']"));
        Assert.Equal("Preview shelters", rows[0].QuerySelector("a[aria-label^='Preview']")!.GetAttribute("aria-label"));
        Assert.Equal("/console/operate/publishing/quick?service=emergency", page.Find("[data-service-add-layer]").GetAttribute("href"));
    }

    [Fact]
    public void WebServices_ListEndpointsAndChangeProtocolsOpensTheTab()
    {
        using var ctx = CreateContext();
        var page = Render(ctx);

        var cards = page.FindAll("[data-service-web-services] li");
        Assert.Equal(2, cards.Count);
        Assert.Equal(Emergency.Endpoints[0].Url + "?f=pjson", cards[0].QuerySelector("a")!.GetAttribute("href"));
        Assert.Null(cards[1].QuerySelector("a"));
        Assert.Contains("Collections only", cards[1].TextContent, StringComparison.Ordinal);

        page.Find("[data-service-web-services] .console-link-button").Click();
        Assert.Equal("true", page.Find("#service-protocols-tab").GetAttribute("aria-selected"));
        ctx.JSInterop.VerifyFocusAsyncInvoke();
    }

    [Fact]
    public void TabQuery_ProtocolsOpensTheProtocolsTabOnLoad()
    {
        using var ctx = CreateContext();
        ctx.Services.GetRequiredService<NavigationManager>().NavigateTo($"/console/operate/services/{Emergency.Name}/settings?tab=protocols");
        var page = ctx.Render<OperateServiceDetailPage>(p => p.Add(c => c.ServiceName, Emergency.Name));
        page.WaitForAssertion(() => Assert.Equal("true", page.Find("#service-protocols-tab").GetAttribute("aria-selected")));
    }

    [Fact]
    public void UnreadSettingsAreNotPresentedAsValues()
    {
        using var ctx = CreateContext(new UnsupportedServiceConfigurationOperation());
        var page = ctx.Render<OperateServiceDetailPage>(p => p.Add(c => c.ServiceName, Emergency.Name));
        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-service-summary]")));

        Assert.Contains("2 protocols", page.Find("[data-service-summary]").TextContent, StringComparison.Ordinal);
        Assert.Empty(page.FindAll("[data-service-access-summary]"));
        var values = page.FindAll(".console-service-kv dd").Select(value => value.TextContent.Trim()).ToArray();
        Assert.Equal("Not available: service settings were not read", values[1]);
        Assert.Equal("Not available: service settings were not read", values[2]);
    }

    [Fact]
    public void ServiceWithoutLayersOrProtocolsSaysSoAndUsesItsPublicPath()
    {
        var empty = new OperateServiceDetail("roads", "Roads", "Geo service", "No layers", "honua-server", [], [], [])
        { FolderId = "folder-1", FolderName = "transport", PublicName = "roads-public" };
        using var ctx = CreateContext(new UnsupportedServiceConfigurationOperation(), empty);
        var page = ctx.Render<OperateServiceDetailPage>(p => p.Add(c => c.ServiceName, empty.Name));
        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-service-summary]")));

        Assert.Contains("Service transport/roads-public · 0 layers · protocols not reported", page.Find("[data-service-summary]").TextContent, StringComparison.Ordinal);
        Assert.Equal("This service has no layers yet.", page.Find("[data-service-layer-status]").TextContent);
        Assert.Empty(page.FindAll(".console-service-layer-table"));
        Assert.Contains("No protocol endpoints were reported", page.Find("[data-service-web-services]").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void EmptyServiceCanBeDeletedFromItsOwnConnection()
    {
        var empty = new OperateServiceDetail("roads", "Roads", "FeatureServer", "No layers", "honua-server", [], [], [])
        { ConnectionId = "conn-7" };
        using var ctx = CreateContext(new UnsupportedServiceConfigurationOperation(), empty);
        var page = ctx.Render<OperateServiceDetailPage>(p => p.Add(c => c.ServiceName, empty.Name));
        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-service-summary]")));

        Assert.Empty(page.FindAll("[data-catalog-delete-unavailable]"));
        Assert.Single(page.FindAll("[data-catalog-delete-toggle]"));
    }

    [Fact]
    public void ServiceWithoutAnyReportedConnectionExplainsWhyItCannotBeDeleted()
    {
        var empty = new OperateServiceDetail("roads", "Roads", "FeatureServer", "No layers", "honua-server", [], [], []);
        using var ctx = CreateContext(new UnsupportedServiceConfigurationOperation(), empty);
        var page = ctx.Render<OperateServiceDetailPage>(p => p.Add(c => c.ServiceName, empty.Name));
        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-service-summary]")));

        Assert.Empty(page.FindAll("[data-catalog-delete-toggle]"));
        Assert.StartsWith("Neither this service nor its layers report a connection", page.Find("[data-catalog-delete-unavailable]").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Administration_ShowsFolderAccessLimitsAndConnection()
    {
        using var ctx = CreateContext();
        var page = Render(ctx);

        var values = page.FindAll(".console-service-administration .console-service-kv dd").Select(value => value.TextContent.Trim()).ToArray();
        Assert.StartsWith("public-safety · Move…", values[0], StringComparison.Ordinal);
        Assert.Equal("Anonymous reading: on · Anonymous editing: off · Read roles: viewer · Write roles: emd-editors", page.Find("[data-service-policy]").TextContent);
        Assert.Equal("4096 × 4096 px · 10,000 features per layer", values[2]);
        Assert.Equal("county-postgis", values[3]);
        Assert.EndsWith("#service-folder-editor", page.Find(".console-service-administration .console-service-kv a").GetAttribute("href"), StringComparison.Ordinal);
        Assert.NotNull(page.Find("#service-folder-editor"));
        Assert.NotNull(page.Find("#service-metadata-editor"));

        page.Find("[data-service-admin-access]").Click();
        Assert.Equal("true", page.Find("#service-access-tab").GetAttribute("aria-selected"));
    }

    private static IRenderedComponent<OperateServiceDetailPage> Render(BunitContext ctx)
    {
        var page = ctx.Render<OperateServiceDetailPage>(p => p.Add(c => c.ServiceName, Emergency.Name));
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("[data-service-access-summary]")));
        return page;
    }

    [Fact]
    public void UnreturnedLayersAndUnresolvedFolderAreNotShownAsEmptyOrRoot()
    {
        var unread = new OperateServiceDetail("bridges", "Bridges", "FeatureServer", "Configured", "honua-server", [], [], [])
        { FolderId = "folder-9", ReportedLayerCount = 3 };
        using var ctx = CreateContext(new UnsupportedServiceConfigurationOperation(), unread);
        var page = ctx.Render<OperateServiceDetailPage>(p => p.Add(c => c.ServiceName, unread.Name));
        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-service-summary]")));

        Assert.Contains("Service …/bridges · 3 layers", page.Find("[data-service-summary]").TextContent, StringComparison.Ordinal);
        Assert.Equal("This service reports 3 layers, but their details were not returned.", page.Find("[data-service-layer-status]").TextContent);
        Assert.StartsWith("Folder name not reported", page.Find(".console-service-kv dd").TextContent.Trim(), StringComparison.Ordinal);
    }

    [Fact]
    public void ProtocolSentenceNamesAServiceWithoutAName()
    {
        var unnamed = new OperateServiceDetail("", "Inspections", "FeatureServer", "Configured", "honua-server", [], [], [])
        { ReportedLayerCount = 1 };
        using var ctx = new BunitContext();

        var section = ctx.Render<ServiceWebServicesV4>(p => p.Add(c => c.Service, unnamed));

        Assert.Equal("Inspections", section.Find("[data-service-label]").TextContent);
        Assert.DoesNotContain("on .", section.Markup, StringComparison.Ordinal);
        Assert.Contains("affects the 1 layer.", section.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void AccessWordingFollowsThePolicySettings()
    {
        using var ctx = CreateContext(new BoundSettings(view => view with { AllowAnonymous = false, AllowAnonymousWrite = true }));
        var page = ctx.Render<OperateServiceDetailPage>(p => p.Add(c => c.ServiceName, Emergency.Name));
        page.WaitForAssertion(() => Assert.NotNull(page.FindAll("[data-service-access-summary]").SingleOrDefault()));

        Assert.Equal(" · anonymous reading off · anonymous editing on", page.Find("[data-service-access-summary]").TextContent);
        Assert.Equal("Anonymous reading: off · Anonymous editing: on · Read roles: viewer · Write roles: emd-editors",
            page.Find("[data-service-policy]").TextContent);
    }

    [Fact]
    public void ServiceWithoutItsOwnPolicySaysSo()
    {
        using var ctx = CreateContext(new BoundSettings(view => view with
        {
            HasAccessPolicy = false,
            AllowAnonymous = false,
            AllowedRoles = [],
            AllowedWriteRoles = []
        }));
        var page = Render(ctx);

        Assert.Equal(" · no service policy", page.Find("[data-service-access-summary]").TextContent);
        Assert.Equal("No service policy is set.", page.Find("[data-service-policy]").TextContent);
    }

    [Fact]
    public void SavingProtocols_ReloadsServiceEndpointsWithoutPageRefresh()
    {
        var data = new MutableServiceDataSource(Emergency);
        var settings = new MutableProtocolsSettings(data);
        using var ctx = new BunitContext();
        ctx.Services.AddSingleton<NavigationManager>(new MountedNavigationManager("/console/"));
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        ctx.Services.AddSingleton<ConsoleAgentContextRegistry>();
        ctx.AddConsoleNotifications();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton<IOperateTransitionDataSource>(data);
        ctx.Services.AddSingleton<IServiceConfigurationOperation>(settings);

        var page = ctx.Render<OperateServiceDetailPage>(p => p.Add(c => c.ServiceName, Emergency.Name));
        page.WaitForAssertion(() => Assert.Equal(2, page.FindAll("[data-service-web-services] li").Count));

        page.Find("#service-protocols-tab").Click();
        page.Find("input[data-protocol='OgcFeatures']").Change(false);
        page.Find("[data-save-protocols]").Click();

        page.WaitForAssertion(() => Assert.Single(page.FindAll("[data-service-web-services] li")));
        Assert.DoesNotContain("OGC API Features", page.Find("[data-service-web-services]").TextContent, StringComparison.Ordinal);
        Assert.Equal(2, data.Reads);
    }

    private sealed class MutableServiceDataSource(OperateServiceDetail initial) : IOperateTransitionDataSource
    {
        public OperateServiceDetail Current { get; set; } = initial;
        public int Reads { get; private set; }

        public Task<OperateTransitionWorkspace> GetWorkspaceAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new OperateTransitionWorkspace([], [], [Current], [], []));

        public Task<OperateConnectionSummary?> FindConnectionAsync(string connectionId, CancellationToken cancellationToken = default) =>
            Task.FromResult<OperateConnectionSummary?>(null);

        public Task<OperateResourceEditPreview?> FindResourceEditAsync(string resourceId, CancellationToken cancellationToken = default) =>
            Task.FromResult<OperateResourceEditPreview?>(null);

        public Task<OperateServiceDetail?> FindServiceAsync(string serviceName, CancellationToken cancellationToken = default) =>
            Task.FromResult<OperateServiceDetail?>(string.Equals(Current.Name, serviceName, StringComparison.OrdinalIgnoreCase) ? Current : null);

        public Task<OperateServicesView> GetServiceViewAsync(string serviceName, CancellationToken cancellationToken = default)
        {
            Reads++;
            return Task.FromResult(new OperateServicesView([Current], []));
        }
    }

    private sealed class MutableProtocolsSettings(MutableServiceDataSource data) : IServiceConfigurationOperation
    {
        private readonly UnsupportedServiceConfigurationOperation _unsupported = new();
        private string[] _enabled = ["FeatureServer", "MapServer", "OgcFeatures"];

        public Task<ServiceSettingsView> GetSettingsAsync(string serviceName, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ServiceSettingsView
            {
                Bound = true,
                ServiceName = serviceName,
                AvailableProtocols = ["FeatureServer", "MapServer", "OgcFeatures"],
                EnabledProtocols = _enabled,
                HasAccessPolicy = true,
                AllowAnonymous = true,
                AllowedRoles = ["viewer"],
                AllowedWriteRoles = ["emd-editors"],
                MapServer = new() { MaxImageWidth = 4096, MaxImageHeight = 4096, MaxFeaturesPerLayer = 10_000 }
            });

        public Task<ServiceConfigurationResult> UpdateProtocolsAsync(ServiceProtocolsCommand command, CancellationToken cancellationToken = default)
        {
            _enabled = command.EnabledProtocols.ToArray();
            data.Current = data.Current with
            {
                Endpoints = data.Current.Endpoints
                    .Where(endpoint => _enabled.Contains(
                        endpoint.Name == "OGC API Features" ? "OgcFeatures" : endpoint.Name,
                        StringComparer.OrdinalIgnoreCase))
                    .ToArray()
            };
            return Task.FromResult(new ServiceConfigurationResult { Succeeded = true, State = "Saved", Detail = "Protocols saved." });
        }

        public Task<ServiceConfigurationResult> SetLayerEnabledAsync(ServiceLayerEnableCommand command, CancellationToken cancellationToken = default) =>
            _unsupported.SetLayerEnabledAsync(command, cancellationToken);

        public Task<ServiceConfigurationResult> UpdateAccessPolicyAsync(ServiceAccessPolicyCommand command, CancellationToken cancellationToken = default) =>
            _unsupported.UpdateAccessPolicyAsync(command, cancellationToken);

        public Task<ServiceConfigurationResult> UpdateMapServerSettingsAsync(ServiceMapServerSettingsCommand command, CancellationToken cancellationToken = default) =>
            _unsupported.UpdateMapServerSettingsAsync(command, cancellationToken);
    }

    private static BunitContext CreateContext(IServiceConfigurationOperation? settings = null, OperateServiceDetail? service = null)
    {
        var ctx = new BunitContext();
        ctx.Services.AddSingleton<Microsoft.AspNetCore.Components.NavigationManager>(new MountedNavigationManager("/console/"));
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        ctx.Services.AddSingleton<ConsoleAgentContextRegistry>();
        ctx.AddConsoleNotifications();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton<IOperateTransitionDataSource>(new FixedServicesDataSource(service ?? Emergency));
        ctx.Services.AddSingleton(settings ?? new BoundSettings());
        return ctx;
    }

    private sealed class BoundSettings(Func<ServiceSettingsView, ServiceSettingsView>? adjust = null) : IServiceConfigurationOperation
    {
        private readonly UnsupportedServiceConfigurationOperation _unsupported = new();

        public Task<ServiceSettingsView> GetSettingsAsync(string serviceName, CancellationToken cancellationToken = default) =>
            Task.FromResult((adjust ?? (view => view))(new ServiceSettingsView
            {
                Bound = true,
                ServiceName = serviceName,
                AvailableProtocols = ["FeatureServer", "MapServer", "OgcFeatures"],
                EnabledProtocols = ["FeatureServer", "MapServer", "OgcFeatures"],
                HasAccessPolicy = true,
                AllowAnonymous = true,
                AllowedRoles = ["viewer"],
                AllowedWriteRoles = ["emd-editors"],
                MapServer = new() { MaxImageWidth = 4096, MaxImageHeight = 4096, MaxFeaturesPerLayer = 10_000 }
            }));

        public Task<ServiceConfigurationResult> UpdateProtocolsAsync(ServiceProtocolsCommand command, CancellationToken cancellationToken = default) =>
            _unsupported.UpdateProtocolsAsync(command, cancellationToken);

        public Task<ServiceConfigurationResult> SetLayerEnabledAsync(ServiceLayerEnableCommand command, CancellationToken cancellationToken = default) =>
            _unsupported.SetLayerEnabledAsync(command, cancellationToken);

        public Task<ServiceConfigurationResult> UpdateAccessPolicyAsync(ServiceAccessPolicyCommand command, CancellationToken cancellationToken = default) =>
            _unsupported.UpdateAccessPolicyAsync(command, cancellationToken);

        public Task<ServiceConfigurationResult> UpdateMapServerSettingsAsync(ServiceMapServerSettingsCommand command, CancellationToken cancellationToken = default) =>
            _unsupported.UpdateMapServerSettingsAsync(command, cancellationToken);
    }
}
