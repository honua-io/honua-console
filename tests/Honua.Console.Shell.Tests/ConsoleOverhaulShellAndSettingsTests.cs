using System.Net;
using System.Security.Claims;
using System.Text;
using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Layout;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Tests;

public sealed class ConsoleOverhaulShellAndSettingsTests
{
    [Fact]
    public void NavigationGroups_HaveFiveCleanNonOverlappingSectionsIncludingFormBuilderAndSecurity()
    {
        var groups = ConsoleNavigation.Groups;
        Assert.Equal(
            ["Overview", "Data & Services", "Operations", "Security & Access", "Settings"],
            groups.Select(group => group.Name).ToArray());

        var allPaths = groups.SelectMany(group => group.Destinations).Select(destination => destination.Path).ToArray();
        Assert.Equal(allPaths.Length, allPaths.Distinct(StringComparer.OrdinalIgnoreCase).Count());

        Assert.Contains("/studio/form", allPaths);
        Assert.Contains("/operate/access/members", allPaths);
        Assert.Contains("/operate/access", allPaths);
        Assert.Contains("/operate/settings/api-keys", allPaths);
        Assert.Contains("/operate/settings/identity", allPaths);
        Assert.Contains("/operate/settings/oauth", allPaths);
        Assert.Contains("/operate/settings/data-security", allPaths);
        Assert.Contains("/operate/settings", allPaths);

        // Catalog admin definitions must not throw.
        var catalogGroups = ConsoleNavigation.Definitions(new CatalogAdminOptions { Enabled = true });
        Assert.Contains(catalogGroups, group => group.Name == "Catalogs");
    }

    [Fact]
    public void ConsoleLayout_RendersPersistentLeftSidebarWithoutTopMegaMenusOrPreviewBanner()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        ctx.Services.AddSingleton(new CatalogAdminOptions());
        ctx.Services.AddSingleton<IConsoleCapabilityManifest>(new ConsoleCapabilityManifest());
        ctx.Services.AddSingleton<IConsoleProductMode>(new ConfiguredConsoleProductMode(ConsoleProductMode.Full));
        ctx.Services.AddSingleton<IConsoleEnvironmentProfileStore>(new StubProfileStore(ActiveProfile));
        ctx.Services.AddSingleton<IConsoleApprovalInboxClient>(new StubInboxClient());
        ctx.Services.AddSingleton<IConsoleProposalRealtimeClient>(new StubRealtimeClient());
        ctx.Services.AddSingleton<IConsolePublicationNavigationSource>(new UnsupportedConsolePublicationNavigationSource());
        ctx.Services.AddSingleton<IConsoleFolderClient>(new UnsupportedConsoleFolderClient());
        ctx.Services.AddSingleton<IConsoleNotificationService, ConsoleNotificationService>();
        ctx.Services.AddSingleton<ConsoleAgentContextRegistry>();
        ctx.Services.AddSingleton<AuthenticationStateProvider>(new SignedInAuthStateProvider());

        var layout = ctx.Render<ConsoleLayout>(parameters => parameters
            .Add(component => component.Body, builder => builder.AddContent(0, "Workspace content")));

        layout.WaitForAssertion(() => Assert.NotNull(layout.Find("[data-console-sidebar]")));

        Assert.Empty(layout.FindAll("header details.console-navigation-menu"));
        Assert.Empty(layout.FindAll("[data-focused-preview]"));
        Assert.Equal(5, layout.FindAll("[data-sidebar-section]").Count);
        Assert.Contains("Form Builder", layout.Find("#console-primary").TextContent, StringComparison.Ordinal);

        // Toggle to Services Tree pane and back
        layout.Find("[data-sidebar-mode='services']").Click();
        Assert.True(layout.Find("#console-primary").HasAttribute("hidden"));
        layout.Find("[data-sidebar-mode='menu']").Click();
        Assert.False(layout.Find("#console-primary").HasAttribute("hidden"));
    }

    [Fact]
    public void OperateSettingsPage_EditsRuntimeSettingsAndCorsOriginsWithoutReadFromColumn()
    {
        var runtimeOp = new StubRuntimeSettingsOperation();
        using var ctx = CreateSettingsContext(runtimeOp);
        var page = ctx.Render<OperateSettingsPage>();

        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-runtime-settings-form]")));

        // Server Info table omits raw "Read from" column
        var infoHeaders = page.FindAll("[data-server-info-table] th").Select(th => th.TextContent.Trim()).ToArray();
        Assert.Equal(["Category", "Setting", "Current value", "Scope"], infoHeaders);
        Assert.DoesNotContain("Read from", infoHeaders);

        // Disabling public catalog surfaces warning and saves cleanly
        page.Find("[data-settings-public-catalog]").Change(false);
        Assert.NotNull(page.Find("[data-settings-catalog-warning]"));
        page.Find("[data-settings-max-records]").Change("2500");
        page.Find("[data-settings-basemap-url]").Change("https://basemaps.example.test/style.json");
        page.Find("[data-settings-runtime-save]").Click();

        page.WaitForAssertion(() => Assert.NotNull(runtimeOp.LastRuntimeUpdate));
        Assert.False(runtimeOp.LastRuntimeUpdate!.PublicCatalogEnabled);
        Assert.Equal(2500, runtimeOp.LastRuntimeUpdate.DefaultMaxRecordCount);
        Assert.Equal("https://basemaps.example.test/style.json", runtimeOp.LastRuntimeUpdate.DefaultBasemapUrl);
        Assert.Contains("Saved", page.Find("[data-settings-runtime-result]").TextContent, StringComparison.Ordinal);

        // Switch to CORS Origins tab -> starts empty (* Allow all), add origin via modal, save
        page.Find("#settings-cors-tab").Click();
        Assert.NotNull(page.Find("[data-cors-allow-all]"));
        page.Find("[data-cors-add-button]").Click();
        Assert.NotNull(page.Find("[data-cors-modal]"));
        page.Find("[data-cors-modal-input]").Change("https://gis.maui.gov/");
        page.Find("[data-cors-modal-confirm]").Click();

        Assert.Single(page.FindAll("[data-cors-origin-row]"));
        page.Find("[data-cors-save]").Click();

        page.WaitForAssertion(() => Assert.NotNull(runtimeOp.LastCorsUpdate));
        Assert.Equal(["https://gis.maui.gov"], runtimeOp.LastCorsUpdate!.AllowedOrigins);
        Assert.Contains("Saved", page.Find("[data-cors-result]").TextContent, StringComparison.Ordinal);

        // Switch to Security tab -> verify 6 security shortcut cards
        page.Find("#settings-security-tab").Click();
        Assert.Equal(6, page.FindAll("[data-settings-security-shortcuts] a").Count);
    }

    [Fact]
    public void OperateSettingsPage_ShowsGracefulFallbackWhenOlderServerDoesNotSupportRuntimeEndpoints()
    {
        using var ctx = CreateSettingsContext(new UnsupportedConsoleServerRuntimeSettingsOperation());
        var page = ctx.Render<OperateSettingsPage>();

        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-runtime-settings-fallback]")));
        page.Find("#settings-cors-tab").Click();
        Assert.NotNull(page.Find("[data-cors-fallback]"));
    }

    [Fact]
    public async Task HonuaServerRuntimeSettingsOperation_RoundTripsRuntimeAndCorsEndpointsAndHandles404Fallback()
    {
        var requests = new List<(HttpMethod Method, string Path, string? Body)>();
        var handler = new StubHttpHandler((req, body) =>
        {
            requests.Add((req.Method, req.RequestUri!.AbsolutePath, body));
            return (req.Method.Method, req.RequestUri.AbsolutePath) switch
            {
                ("GET", "/api/v1/admin/settings/runtime") => JsonResponse("""{"success":true,"data":{"publicCatalogEnabled":true,"defaultMaxRecordCount":2000,"defaultBasemapUrl":"https://tiles.example/style.json","hasMapboxToken":true,"source":"database"}}"""),
                ("PUT", "/api/v1/admin/settings/runtime") => JsonResponse("""{"success":true,"data":{"publicCatalogEnabled":false,"defaultMaxRecordCount":5000,"defaultBasemapUrl":"","hasMapboxToken":false,"source":"database"}}"""),
                ("GET", "/api/v1/admin/security/cors") => JsonResponse("""{"success":true,"data":{"allowedOrigins":["https://app.example.com"],"allowCredentials":true,"preflightMaxAgeMinutes":15,"source":"database"}}"""),
                ("PUT", "/api/v1/admin/security/cors") => JsonResponse("""{"success":true,"data":{"allowedOrigins":["https://maps.example.com"],"allowCredentials":false,"preflightMaxAgeMinutes":10,"source":"database"}}"""),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound)
            };
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://server.example.test") };
        using var op = new HonuaServerRuntimeSettingsOperation(http);

        var runtime = await op.GetRuntimeSettingsAsync();
        Assert.True(runtime.Bound);
        Assert.Equal(2000, runtime.DefaultMaxRecordCount);
        Assert.True(runtime.HasMapboxToken);

        var savedRuntime = await op.SaveRuntimeSettingsAsync(new ConsoleServerRuntimeSettingsUpdate
        {
            PublicCatalogEnabled = false,
            DefaultMaxRecordCount = 5000,
            ClearMapboxToken = true
        });
        Assert.True(savedRuntime.Succeeded);
        Assert.False(savedRuntime.Settings!.PublicCatalogEnabled);

        var cors = await op.GetCorsPolicyAsync();
        Assert.True(cors.Bound);
        Assert.Equal(["https://app.example.com"], cors.AllowedOrigins);
        Assert.True(cors.AllowCredentials);

        var savedCors = await op.SaveCorsPolicyAsync(new ConsoleCorsPolicyUpdate
        {
            AllowedOrigins = ["https://maps.example.com"],
            AllowCredentials = false,
            PreflightMaxAgeMinutes = 10
        });
        Assert.True(savedCors.Succeeded);
        Assert.Equal(["https://maps.example.com"], savedCors.Policy!.AllowedOrigins);

        // 404 fallback
        using var notFoundHttp = new HttpClient(new StubHttpHandler((_, _) => new HttpResponseMessage(HttpStatusCode.NotFound)))
        {
            BaseAddress = new Uri("https://older.example.test")
        };
        using var olderOp = new HonuaServerRuntimeSettingsOperation(notFoundHttp);
        var unsupportedRuntime = await olderOp.GetRuntimeSettingsAsync();
        Assert.False(unsupportedRuntime.Bound);
        Assert.False(unsupportedRuntime.Supported);
        var unsupportedCors = await olderOp.GetCorsPolicyAsync();
        Assert.False(unsupportedCors.Bound);
        Assert.False(unsupportedCors.Supported);
    }

    [Fact]
    public void HomeDashboard_RendersKpiCardsAndQuickActionsForSignedInProfile()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        ctx.Services.AddSingleton(new CatalogAdminOptions());
        ctx.Services.AddSingleton<IConsoleEnvironmentProfileStore>(new StubProfileStore(ActiveProfile));
        ctx.Services.AddSingleton<IConsoleApprovalInboxClient>(new StubInboxClient());
        ctx.Services.AddSingleton<IConsoleProposalRealtimeClient>(new StubRealtimeClient());
        ctx.Services.AddSingleton<IConsoleCapabilityManifest>(new ConsoleCapabilityManifest());
        ctx.Services.AddSingleton<IOpsHealthDataSource>(new StubOpsHealthDataSource());
        ctx.Services.AddSingleton<IConsoleOpsFindingsClient>(new StubOpsFindingsClient());
        ctx.Services.AddSingleton<IOperateTransitionDataSource>(new StubSettingsDataSource());

        var page = ctx.Render<ConsoleHomePage>();

        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-home-kpis]")));
        Assert.Equal(4, page.FindAll("[data-kpi]").Count);
        Assert.Equal(4, page.FindAll("[data-home-cta]").Count);
        Assert.NotNull(page.Find("[data-home-cta='add-connection']"));
        Assert.NotNull(page.Find("[data-home-cta='add-data']"));
        Assert.NotNull(page.Find("[data-home-cta='create-api-key']"));
        Assert.NotNull(page.Find("[data-home-cta='add-user']"));
    }

    [Fact]
    public void OverhaulStylesheetRegisteredAndDevDemoPageRemoved()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var shellDir = Path.Combine(root, "src", "Honua.Console.Shell");
        var mainCss = File.ReadAllText(Path.Combine(shellDir, "wwwroot", "honua-console.css"));

        Assert.Contains("@import url(\"css/console-overhaul.css\");", mainCss, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(shellDir, "wwwroot", "css", "console-overhaul.css")));
        Assert.False(File.Exists(Path.Combine(shellDir, "Pages", "UnsavedChangesGuardDemoPage.razor")));
    }

    private static ConsoleEnvironmentProfile ActiveProfile => new()
    {
        Id = "maui-demo",
        DisplayName = "Maui GIS Server",
        ServerBaseUri = new Uri("https://localhost:8787/")
    };

    private static BunitContext CreateSettingsContext(IConsoleServerRuntimeSettingsOperation runtimeOp)
    {
        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        ctx.Services.AddSingleton<IOperateTransitionDataSource>(new StubSettingsDataSource());
        ctx.Services.AddSingleton<IConsoleServerRuntimeSettingsOperation>(runtimeOp);
        return ctx;
    }

    private static HttpResponseMessage JsonResponse(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json")
    };

    private sealed class SignedInAuthStateProvider : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() =>
            Task.FromResult(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "admin")], "test"))));
    }

    private sealed class StubRuntimeSettingsOperation : IConsoleServerRuntimeSettingsOperation
    {
        public ConsoleServerRuntimeSettingsUpdate? LastRuntimeUpdate { get; private set; }
        public ConsoleCorsPolicyUpdate? LastCorsUpdate { get; private set; }

        public Task<ConsoleServerRuntimeSettings> GetRuntimeSettingsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new ConsoleServerRuntimeSettings
            {
                Bound = true,
                Supported = true,
                PublicCatalogEnabled = true,
                DefaultMaxRecordCount = 1000,
                DefaultBasemapUrl = "https://demotiles.maplibre.org/style.json",
                HasMapboxToken = false,
                Source = "configuration"
            });

        public Task<ConsoleServerRuntimeSettingsSaveResult> SaveRuntimeSettingsAsync(ConsoleServerRuntimeSettingsUpdate update, CancellationToken cancellationToken = default)
        {
            LastRuntimeUpdate = update;
            return Task.FromResult(new ConsoleServerRuntimeSettingsSaveResult
            {
                Succeeded = true,
                State = "Saved",
                Detail = "Saved runtime settings.",
                Settings = new ConsoleServerRuntimeSettings
                {
                    Bound = true,
                    Supported = true,
                    PublicCatalogEnabled = update.PublicCatalogEnabled ?? true,
                    DefaultMaxRecordCount = update.DefaultMaxRecordCount ?? 1000,
                    DefaultBasemapUrl = update.DefaultBasemapUrl,
                    HasMapboxToken = !update.ClearMapboxToken && !string.IsNullOrWhiteSpace(update.MapboxToken),
                    Source = "database"
                }
            });
        }

        public Task<ConsoleCorsPolicy> GetCorsPolicyAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new ConsoleCorsPolicy
            {
                Bound = true,
                Supported = true,
                AllowedOrigins = [],
                AllowCredentials = false,
                PreflightMaxAgeMinutes = 10,
                Source = "configuration"
            });

        public Task<ConsoleCorsPolicySaveResult> SaveCorsPolicyAsync(ConsoleCorsPolicyUpdate update, CancellationToken cancellationToken = default)
        {
            LastCorsUpdate = update;
            return Task.FromResult(new ConsoleCorsPolicySaveResult
            {
                Succeeded = true,
                State = "Saved",
                Detail = "Saved CORS origins.",
                Policy = new ConsoleCorsPolicy
                {
                    Bound = true,
                    Supported = true,
                    AllowedOrigins = update.AllowedOrigins,
                    AllowCredentials = update.AllowCredentials ?? false,
                    PreflightMaxAgeMinutes = update.PreflightMaxAgeMinutes ?? 10,
                    Source = "database"
                }
            });
        }
    }

    private sealed class StubSettingsDataSource : IOperateTransitionDataSource
    {
        public Task<OperateTransitionWorkspace> GetWorkspaceAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new OperateTransitionWorkspace(
                Connections: [new OperateConnectionSummary("c1", "Maui PostGIS", "PostgreSQL/PostGIS", "localhost", "honua", "Healthy", "now", null)],
                ResourceEdits: [],
                Services: [],
                SettingsChanges: [new OperateSettingsChange("s1", "License", "Edition", "Enterprise", "Server", false, "None", "/api/v1/admin/license")],
                CapabilityStates: []));

        public Task<OperateConnectionSummary?> FindConnectionAsync(string connectionId, CancellationToken cancellationToken = default) =>
            Task.FromResult<OperateConnectionSummary?>(null);

        public Task<OperateResourceEditPreview?> FindResourceEditAsync(string resourceId, CancellationToken cancellationToken = default) =>
            Task.FromResult<OperateResourceEditPreview?>(null);

        public Task<OperateServiceDetail?> FindServiceAsync(string serviceName, CancellationToken cancellationToken = default) =>
            Task.FromResult<OperateServiceDetail?>(null);
    }

    private sealed class StubProfileStore(ConsoleEnvironmentProfile profile) : IConsoleEnvironmentProfileStore
    {
        public Task<IReadOnlyList<ConsoleEnvironmentProfile>> ListProfilesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ConsoleEnvironmentProfile>>([profile]);
        public Task<ConsoleEnvironmentProfile?> GetProfileAsync(string profileId, CancellationToken cancellationToken = default) =>
            Task.FromResult<ConsoleEnvironmentProfile?>(profile);
        public Task<ConsoleEnvironmentProfile?> GetActiveProfileAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<ConsoleEnvironmentProfile?>(profile);
        public Task UpsertProfileAsync(ConsoleEnvironmentProfile p, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task ActivateProfileAsync(string profileId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<ConsoleEnvironmentState?> GetStateAsync(string profileId, CancellationToken cancellationToken = default) =>
            Task.FromResult<ConsoleEnvironmentState?>(null);
        public Task SaveStateAsync(ConsoleEnvironmentState state, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class StubInboxClient : IConsoleApprovalInboxClient
    {
        public Task<OperateSectionResult<ApprovalInboxSnapshot>> GetInboxAsync(string? status = null, string? kind = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(OperateSectionResult<ApprovalInboxSnapshot>.Allowed(ApprovalInboxSnapshot.Empty));
    }

    private sealed class StubRealtimeClient : IConsoleProposalRealtimeClient
    {
        public bool IsConnected => true;
        public event Action<ConsoleProposalEvent>? ProposalChanged { add { } remove { } }
        public Task StartAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class StubOpsHealthDataSource : IOpsHealthDataSource
    {
        public Task<OperateSectionResult<OpsHealthView>> GetSnapshotAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(OperateSectionResult<OpsHealthView>.Denied(OperateSectionStatus.Unavailable, "n/a"));
        public Task<OperateSectionResult<OpsHealthTrendView>> GetHistoryAsync(OpsHealthTrendRangeSelection selection, CancellationToken cancellationToken = default) =>
            Task.FromResult(OperateSectionResult<OpsHealthTrendView>.Denied(OperateSectionStatus.Unsupported, "n/a"));
    }

    private sealed class StubOpsFindingsClient : IConsoleOpsFindingsClient
    {
        public Task<OperateSectionResult<OpsFindingsListResponse>> ListAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(OperateSectionResult<OpsFindingsListResponse>.Denied(OperateSectionStatus.Unavailable, "n/a"));
        public Task<OperateSectionResult<OpsFindingProposeResponse>> ProposeAsync(string findingId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class StubHttpHandler(Func<HttpRequestMessage, string?, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            return responder(request, body);
        }
    }
}
