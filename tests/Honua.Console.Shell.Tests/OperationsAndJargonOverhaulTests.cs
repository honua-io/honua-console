using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Tests;

public sealed class OperationsAndJargonOverhaulTests
{
    [Fact]
    public void OperateHealthPage_RendersMonitoringTabsSvgKpisAndPreservesNotDeclaredBadge()
    {
        using var ctx = new BunitContext();
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        ctx.Services.AddSingleton<IOpsHealthDataSource>(new OperationsStubHealthSource(BuildHealthView()));

        var page = ctx.Render<OperateHealthPage>();
        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-monitoring-kpi-strip]")));

        Assert.Equal("/operate/health", page.Find("[data-monitoring-tab='health']").GetAttribute("href"));
        Assert.Equal("/operate/metrics", page.Find("[data-monitoring-tab='metrics']").GetAttribute("href"));
        Assert.True(page.FindAll("[data-monitoring-kpi-strip] svg.operate-kpi-spark").Count >= 4);
        Assert.Contains("not declared", page.Markup, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(">skewed<", page.Markup, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("GET /api/v1/admin/observability/ops-health/history", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void OperateMetricsPage_RendersMonitoringTabsAndSvgKpiSummary()
    {
        using var ctx = new BunitContext();
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        ctx.Services.AddSingleton<IOperateMetricsDataSource>(new OperationsStubMetricsSource(BuildMetricsSnapshot()));

        var page = ctx.Render<OperateMetricsPage>();
        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-monitoring-kpi-strip]")));

        Assert.Equal("/operate/health", page.Find("[data-monitoring-tab='health']").GetAttribute("href"));
        Assert.Equal("/operate/metrics", page.Find("[data-monitoring-tab='metrics']").GetAttribute("href"));
        Assert.Equal(4, page.FindAll("[data-monitoring-kpi-strip] svg.operate-kpi-spark").Count);
        Assert.Equal(6, page.FindAll(".operate-section-nav a").Count);
    }

    [Fact]
    public void ShareManagePage_UsesCleanTabsAndScrubsInternalJargon()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.JSInterop.SetupModule("./_content/Honua.Console.Shell/unsaved-changes-guard.js").Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        ctx.Services.AddSingleton<IConsoleCapabilityManifest>(new ConsoleCapabilityManifest([ConsoleCapabilityKeys.PersistentCatalog]));
        ctx.Services.AddSingleton<IShareAccessDataSource>(new HonuaServerShareAccessDataSource(new OperationsStubShareClient(BuildShareProjection())));
        ctx.Services.AddSingleton<IConsoleCatalogClient>(new OperationsStubCatalogClient());

        var nav = ctx.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo(nav.GetUriWithQueryParameter("itemId", "item-1"));

        var page = ctx.Render<ShareManagePage>();
        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-share-tabs]")));

        Assert.Equal("Public Access", page.Find("[data-share-tab='link']").TextContent.Trim());
        Assert.Equal("Embed & Domains", page.Find("[data-share-tab='embed']").TextContent.Trim());
        Assert.Equal("Open Data", page.Find("[data-share-tab='opendata']").TextContent.Trim());
        Assert.DoesNotContain("provenance closure", page.Markup, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("dependency closure", page.Markup, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Server Capability States", page.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("(contract:", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void CatalogPage_FiltersReactivelyAndRendersRemovableFilterPills()
    {
        var client = new OperationsStubCatalogClient();
        using var ctx = new BunitContext();
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        ctx.Services.AddSingleton<IConsoleCapabilityManifest>(new ConsoleCapabilityManifest([ConsoleCapabilityKeys.PersistentCatalog]));
        ctx.Services.AddSingleton<IConsoleCatalogClient>(client);
        ctx.Services.AddSingleton<IConsoleCatalogReadContextResolver>(new OperationsAuthenticatedCatalogResolver());
        ctx.Services.AddSingleton<IOperateTransitionDataSource>(new UnsupportedOperateTransitionDataSource());

        var page = ctx.Render<CatalogPage>();
        page.WaitForAssertion(() => Assert.Single(client.Requests));
        Assert.Equal("get", page.Find("[data-catalog-filter-form]").GetAttribute("method"));
        Assert.Equal("/catalog", page.Find("[data-catalog-filter-form]").GetAttribute("action"));

        page.Find("[data-catalog-filter='q']").Input("parcels");
        page.WaitForAssertion(() => Assert.Equal("parcels", client.Requests[^1].Query));
        Assert.NotNull(page.Find("[data-catalog-filter-pill='q']"));

        page.Find("[data-catalog-filter='visibility']").Change("public");
        page.WaitForAssertion(() => Assert.Equal("public", client.Requests[^1].Sharing));
        Assert.NotNull(page.Find("[data-catalog-filter-pill='visibility']"));

        page.Find("[data-catalog-clear-filters]").Click();
        page.WaitForAssertion(() => Assert.Equal(string.Empty, client.Requests[^1].Query));
        Assert.Empty(page.FindAll("[data-catalog-active-filters]"));
    }

    [Fact]
    public void SupportPage_TucksSreFieldsIntoCollapsedAdvancedDiagnostics()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        ctx.Services.AddSingleton<IConsoleSupportTicketClient>(new OperationsStubSupportClient());
        ctx.Services.AddSingleton<IConsoleSupportDeflectionLog>(new OperationsNoopDeflectionLog());
        var profiles = new InMemoryConsoleEnvironmentProfileStore([]);
        var sessions = new InMemoryConsoleAccountSessionStore();
        ctx.Services.AddSingleton(new HttpClient(new OperationsNoNetworkHandler()));
        ctx.Services.AddSingleton(provider => new ConsoleSupportContextBuilder(
            profiles,
            sessions,
            new HttpConsoleOperateObservabilityClient(provider.GetRequiredService<HttpClient>(), profiles, sessions)));
        ctx.Services.AddSingleton<IConsoleSupportKnowledgeBase, OperationsEmptyKnowledgeBase>();

        var page = ctx.Render<SupportPage>();
        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-support-advanced]")));

        var advanced = page.Find("[data-support-advanced]");
        Assert.Equal("DETAILS", advanced.TagName);
        Assert.False(advanced.HasAttribute("open"));
        Assert.Contains("Advanced diagnostics", advanced.TextContent, StringComparison.Ordinal);
        Assert.Contains("Urgency", page.Markup, StringComparison.Ordinal);
        Assert.Contains("Affected area or service", page.Markup, StringComparison.Ordinal);
        Assert.Equal(2, page.FindAll("select").Count);
        Assert.Equal(4, page.FindAll("input:not([type=checkbox])").Count);
    }

    [Fact]
    public void SupportPage_MasksDiagnosticTelemetryKeyInput()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        ctx.Services.AddSingleton<IConsoleSupportTicketClient>(new OperationsStubSupportClient());
        ctx.Services.AddSingleton<IConsoleSupportDeflectionLog>(new OperationsNoopDeflectionLog());
        var profiles = new InMemoryConsoleEnvironmentProfileStore([]);
        var sessions = new InMemoryConsoleAccountSessionStore();
        ctx.Services.AddSingleton(new HttpClient(new OperationsNoNetworkHandler()));
        ctx.Services.AddSingleton(provider => new ConsoleSupportContextBuilder(
            profiles,
            sessions,
            new HttpConsoleOperateObservabilityClient(provider.GetRequiredService<HttpClient>(), profiles, sessions)));
        ctx.Services.AddSingleton<IConsoleSupportKnowledgeBase, OperationsEmptyKnowledgeBase>();

        var page = ctx.Render<SupportPage>();
        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-support-advanced]")));

        var keyInput = page.Find("input[placeholder='Optional key for automated telemetry pull']");
        Assert.Equal("password", keyInput.GetAttribute("type"));
        Assert.Equal("off", keyInput.GetAttribute("autocomplete"));
    }

    [Fact]
    public void OperateAlertRuleDetailPage_OffersOnlyOperatorsAndSettingsTheServerStores()
    {
        var profiles = CreateActiveProfiles();
        var http = new HttpClient(new OperationsAlertRuleStubHandler());
        var obs = new HttpConsoleOperateObservabilityClient(http, profiles, new InMemoryConsoleAccountSessionStore());
        var rules = new HttpConsoleAlertRulesClient(http, profiles);

        using var ctx = new BunitContext();
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        ctx.Services.AddSingleton<IConsoleCapabilityManifest>(new ConsoleCapabilityManifest([ConsoleCapabilityKeys.RealtimeAlerting]));
        ctx.Services.AddSingleton<IOperateAlertRulesDataSource>(new ServerOperateAlertRulesDataSource(obs, rules));
        ctx.Services.AddSingleton<IConsoleNotificationService>(new ConsoleNotificationService());

        var page = ctx.Render<OperateAlertRuleDetailPage>(p => p.Add(c => c.RuleId, "42"));
        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-alert-rule-editor]")));

        var opSelect = page.Find("[data-rule-operator]");
        Assert.Equal("SELECT", opSelect.TagName);
        Assert.Contains("custom_op (custom)", opSelect.TextContent, StringComparison.Ordinal);
        Assert.Equal(
            [">", ">=", "<", "<=", "==", "!=", "enter", "exit", "dwell", "custom_op"],
            page.FindAll("[data-rule-operator] option").Select(option => option.GetAttribute("value")));
        Assert.DoesNotContain("window", page.Find("[data-alert-rule-editor]").TextContent, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("(contract:", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void OperateDeployPage_StripsCapabilityKickersAndCollapsesManualTrackDisclosure()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.SetupModule(ConsoleOverlayFocusTrap.ModulePath).Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        ctx.Services.AddSingleton<IConsoleCapabilityManifest>(new ConsoleCapabilityManifest([ConsoleCapabilityKeys.CrossEnvironmentPromotion]));
        ctx.Services.AddSingleton<IConsoleDeployApprovalClient>(new InMemoryConsoleDeployApprovalClient());
        ctx.Services.AddSingleton<IConsoleServerVersionClient>(new InMemoryConsoleServerVersionClient(OperateSectionStatus.Unavailable, "n/a"));
        ctx.Services.AddSingleton<IConsoleGitOpsReleaseClient>(new OperationsEmptyReleaseClient());
        ctx.Services.AddSingleton<IConsoleDeployOperationsClient>(new InMemoryConsoleDeployOperationsClient());

        var page = ctx.Render<OperateDeployPage>();
        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-track-operation-disclosure]")));

        var disclosure = page.Find("[data-track-operation-disclosure]");
        Assert.Equal("DETAILS", disclosure.TagName);
        Assert.False(disclosure.HasAttribute("open"));
        Assert.Contains("Track an operation by ID", disclosure.TextContent, StringComparison.Ordinal);
        Assert.DoesNotContain("Capability 1", page.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("Capability 2", page.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("Capability 3", page.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("Human-in-the-loop", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void StudioStyleEditorPage_StripsAdrJargonAndSyncsVisualPresetsToJson()
    {
        var styleClient = new HonuaOgcStylesHttpClient(
            new HttpClient(new OperationsStyleStubHandler()),
            new HonuaOgcStylesClientOptions(new Uri("https://server.example"), AuthorityBindingSupported: true));

        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.JSInterop.SetupModule("./_content/Honua.Console.Shell/unsaved-changes-guard.js").Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        ctx.Services.AddSingleton<IStudioMapStyleCatalogDataSource>(
            new HonuaServerStudioMapStyleCatalogDataSource(styleClient, new OperationsStaticAuthorityValidator()));

        var page = ctx.Render<StudioStyleEditorPage>(p => p.Add(c => c.StyleId, "parcels"));
        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-style-visual-controls]")));

        Assert.DoesNotContain("ADR-0002", page.Markup, StringComparison.Ordinal);
        Assert.Single(page.FindAll(".console-panel"));

        page.Find("[data-style-preset='amber']").Click();
        var updatedJson = page.Find("[data-style-content]").GetAttribute("value") ?? page.Find("[data-style-content]").TextContent;
        Assert.Contains("#d97706", updatedJson, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("#78350f", updatedJson, StringComparison.OrdinalIgnoreCase);
    }

    private static OpsHealthView BuildHealthView()
    {
        const string json = """
            {
              "overallStatus": "Healthy",
              "servingLatency": {
                "windowLabel": "last 5m",
                "protocols": [
                  { "protocol": "FeatureServer", "requestCount": 120, "errorCount": 0, "p50Ms": 12, "p95Ms": 35, "p99Ms": 60, "maxMs": 90 }
                ]
              },
              "deploy": {
                "readyForCoordinatedDeploy": true,
                "pendingMigrationsCount": 0,
                "pendingContractScriptsCount": 0,
                "platformRelease": { "releaseDeclared": false, "isCoVersioned": false, "skewedIds": [] }
              }
            }
            """;
        var snapshot = System.Text.Json.JsonSerializer.Deserialize<OpsHealthSnapshotResponse>(json)!;
        return OpsHealthDataSource.Map(snapshot);
    }

    private static OperateMetricsSnapshot BuildMetricsSnapshot()
    {
        var ok = new OperateStatus("Healthy", "Within threshold");
        return new OperateMetricsSnapshot(
            ConnectionPool: OperateMetricSection<OperateConnectionPoolMetric>.Allowed(new OperateConnectionPoolMetric(
                new OperateMetricBar(42, "42.0%", ok, true), ok, "Healthy", 0, 0, null, "now")),
            Cache: OperateMetricSection<OperateCacheMetric>.Allowed(new OperateCacheMetric(
                new OperateMetricBar(88, "88.0%", ok, true), ok, [], "now")),
            Resources: OperateMetricSection<OperateResourceMetric>.Allowed(new OperateResourceMetric(
                256, 256L * 1024 * 1024, "Low", ok, ok, 12, 3, 1, 64L * 1024 * 1024, "now")),
            UploadQueue: OperateMetricSection<OperateUploadQueueMetric>.Allowed(new OperateUploadQueueMetric(
                new OperateMetricBar(10, "10.0%", ok, true), 1, 10, 0, 4, ok, "now")),
            DatabaseResilience: OperateMetricSection<OperateDatabaseResilienceMetric>.Allowed(new OperateDatabaseResilienceMetric(
                new OperateMetricBar(0, "0.0%", ok, true), true, 0, 0,
                new OperateMetricBar(42, "42.0%", ok, true), ok, "Healthy", [], "now")),
            Health: OperateMetricSection<OperateComprehensiveHealthMetric>.Allowed(new OperateComprehensiveHealthMetric(
                ok, "Healthy", "4 ms", [], "now")));
    }

    private static HonuaConsoleShareProjection BuildShareProjection() => new()
    {
        ItemId = "item-1",
        ItemName = "parcels-map",
        ItemTitle = "Maui Parcels",
        ItemType = "map",
        OwnerId = "gis-admin",
        AccessTier = HonuaConsoleShareAccessTiers.PublicIndexed,
        PublicLinkEnabled = true,
        EmbedEnabled = true,
        EmbedAudience = HonuaConsoleEmbedAudiences.Map,
        OpenDataEligible = true,
        AnonymousEligible = true,
        CallerPermissions = ["view", "share", "embed", "administer"],
        UpdatedAt = DateTimeOffset.UtcNow,
        UpdatedById = "gis-admin"
    };

    private static InMemoryConsoleEnvironmentProfileStore CreateActiveProfiles()
    {
        var profile = new ConsoleEnvironmentProfile
        {
            Id = "live",
            DisplayName = "Live Server",
            ServerBaseUri = new Uri("https://server.example"),
            UpdatedAt = DateTimeOffset.UtcNow,
            Account = new ConsoleAccountBinding { AuthMode = ConsoleAccountAuthMode.AccountRbac, AccountId = "admin" }
        };
        return new InMemoryConsoleEnvironmentProfileStore([profile], activeProfileId: profile.Id);
    }
}
