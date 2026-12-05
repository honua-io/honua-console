using System.Security.Claims;
using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Layout;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Tests;

public sealed class ConsoleOverhaulShellAndSettingsTests
{
    [Fact]
    public void NavigationGroups_HaveCleanNonOverlappingSectionsIncludingFormBuilderAndSecurity()
    {
        var groups = ConsoleNavigation.Groups;
        Assert.Equal(
            ["Overview", "Data & Services", "Studio", "Operations", "Security & Access", "Settings"],
            groups.Select(group => group.Name).ToArray());
        Assert.DoesNotContain(ConsoleNavigation.EnabledGroups(new CatalogAdminOptions(), configuration: null), group => group.Name == "Studio");

        var allPaths = groups.SelectMany(group => group.Destinations).Select(destination => destination.Path).ToArray();
        Assert.Equal(allPaths.Length, allPaths.Distinct(StringComparer.OrdinalIgnoreCase).Count());

        Assert.Contains("/studio/form", allPaths);
        Assert.Contains("/studio/processes", allPaths);
        Assert.Contains("/share/public", allPaths);
        Assert.Contains("/operate/access/members", allPaths);
        Assert.Contains("/operate/access", allPaths);
        Assert.Contains("/operate/settings/api-keys", allPaths);
        Assert.Contains("/operate/settings/identity", allPaths);
        Assert.Contains("/operate/settings/oauth", allPaths);
        Assert.Contains("/operate/settings/data-security", allPaths);
        Assert.Contains("/operate/settings", allPaths);

        var catalogGroups = ConsoleNavigation.Definitions(new CatalogAdminOptions { Enabled = true });
        Assert.Contains(catalogGroups, group => group.Name == "Catalogs");
    }

    [Fact]
    public void ConsoleLayout_RendersPersistentLeftSidebarWithoutTopMegaMenusOrPreviewBanner()
    {
        using var ctx = CreateLayoutContext();
        var layout = ctx.Render<ConsoleLayout>(parameters => parameters
            .Add(component => component.Body, builder => builder.AddContent(0, "Workspace content")));

        layout.WaitForAssertion(() => Assert.NotNull(layout.Find("[data-console-sidebar]")));

        Assert.Empty(layout.FindAll("header details.console-navigation-menu"));
        Assert.Empty(layout.FindAll("[data-focused-preview]"));
        Assert.Equal(5, layout.FindAll("[data-sidebar-section]").Count);
        Assert.Contains("Form Builder", layout.Find("#console-primary").TextContent, StringComparison.Ordinal);

        layout.Find("[data-sidebar-mode='services']").Click();
        Assert.True(layout.Find("#console-primary").HasAttribute("hidden"));
        layout.Find("[data-sidebar-mode='menu']").Click();
        Assert.False(layout.Find("#console-primary").HasAttribute("hidden"));
    }

    [Fact]
    public void HomeDashboard_RendersKpiCardsAndQuickActionsForSignedInProfile()
    {
        using var ctx = CreateHomeContext();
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

    private static BunitContext CreateLayoutContext()
    {
        var ctx = new BunitContext();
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
        return ctx;
    }

    private static BunitContext CreateHomeContext()
    {
        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        ctx.Services.AddSingleton(new CatalogAdminOptions());
        ctx.Services.AddSingleton<IConsoleEnvironmentProfileStore>(new StubProfileStore(ActiveProfile));
        ctx.Services.AddSingleton<IConsoleApprovalInboxClient>(new StubInboxClient());
        ctx.Services.AddSingleton<IConsoleProposalRealtimeClient>(new StubRealtimeClient());
        ctx.Services.AddSingleton<IConsoleCapabilityManifest>(new ConsoleCapabilityManifest());
        ctx.Services.AddSingleton<IOpsHealthDataSource>(new StubOpsHealthDataSource());
        ctx.Services.AddSingleton<IConsoleOpsFindingsClient>(new StubOpsFindingsClient());
        ctx.Services.AddSingleton<IOperateTransitionDataSource>(new OverhaulTransitionDataSource());
        return ctx;
    }

    private sealed class SignedInAuthStateProvider : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() =>
            Task.FromResult(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "admin")], "test"))));
    }

    internal sealed class OverhaulTransitionDataSource : IOperateTransitionDataSource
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
}
