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
                "platformRelease": {
                  "releaseDeclared": false,
                  "isCoVersioned": false,
                  "skewedIds": []
                }
              }
            }
            """;
        var snapshot = System.Text.Json.JsonSerializer.Deserialize<OpsHealthSnapshotResponse>(json)!;
        var view = OpsHealthDataSource.Map(snapshot);

        using var ctx = new BunitContext();
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        ctx.Services.AddSingleton<IOpsHealthDataSource>(new StubHealthSource(view));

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
        var ok = new OperateStatus("Healthy", "Within threshold");
        var snapshot = new OperateMetricsSnapshot(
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

        using var ctx = new BunitContext();
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        ctx.Services.AddSingleton<IOperateMetricsDataSource>(new StubMetricsSource(snapshot));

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
        var share = new ShareAccessView(
            ItemId: "item-1",
            ItemName: "parcels-map",
            ItemTitle: "Maui Parcels",
            ItemType: "map",
            OwnerId: "gis-admin",
            AccessTier: HonuaConsoleShareAccessTiers.PublicIndexed,
            PublicLinkEnabled: true,
            EmbedEnabled: true,
            EmbedAudience: HonuaConsoleEmbedAudiences.Map,
            OpenDataEligible: true,
            AnonymousEligible: true,
            CanShare: true,
            CanEmbed: true,
            CanAdminister: true,
            PublicLinkTokens: [],
            UpdatedAt: DateTimeOffset.UtcNow,
            UpdatedById: "gis-admin");

        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.JSInterop.SetupModule("./_content/Honua.Console.Shell/unsaved-changes-guard.js").Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        ctx.Services.AddSingleton<IConsoleCapabilityManifest>(new ConsoleCapabilityManifest([ConsoleCapabilityKeys.PersistentCatalog]));
        ctx.Services.AddSingleton<IShareAccessDataSource>(new StubShareSource(share));
        ctx.Services.AddSingleton<IConsoleCatalogClient>(new StubCatalogClient());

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
        var client = new StubCatalogClient();
        using var ctx = new BunitContext();
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        ctx.Services.AddSingleton<IConsoleCapabilityManifest>(new ConsoleCapabilityManifest([ConsoleCapabilityKeys.PersistentCatalog]));
        ctx.Services.AddSingleton<IConsoleCatalogClient>(client);
        ctx.Services.AddSingleton<IConsoleCatalogReadContextResolver>(new AuthenticatedCatalogResolver());
        ctx.Services.AddSingleton<IOperateTransitionDataSource>(new UnsupportedOperateTransitionDataSource());

        var page = ctx.Render<CatalogPage>();
        page.WaitForAssertion(() => Assert.Single(client.Requests));
        Assert.Null(page.Find("[data-catalog-filter-form]").GetAttribute("method"));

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
        ctx.Services.AddSingleton<IConsoleSupportTicketClient>(new StubSupportClient());
        ctx.Services.AddSingleton<IConsoleSupportDeflectionLog>(new NoopDeflectionLog());
        var profiles = new InMemoryConsoleEnvironmentProfileStore([]);
        var sessions = new InMemoryConsoleAccountSessionStore();
        ctx.Services.AddSingleton(new HttpClient(new NoNetworkHandler()));
        ctx.Services.AddSingleton(provider => new ConsoleSupportContextBuilder(
            profiles,
            sessions,
            new HttpConsoleOperateObservabilityClient(provider.GetRequiredService<HttpClient>(), profiles, sessions)));
        ctx.Services.AddSingleton<IConsoleSupportAssistantClient, UnsupportedConsoleSupportAssistantClient>();
        ctx.Services.AddSingleton<IConsoleSupportKnowledgeBase, EmptyKnowledgeBase>();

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
    public void OperateAlertRuleDetailPage_UsesDropdownsForOperatorAndWindowWithCustomFallback()
    {
        var rule = new OperateAlertRuleDefinition(
            RuleId: "rule-42",
            Name: "Slow tile responses",
            RuleType: "threshold",
            Enabled: false,
            Status: new OperateStatus("Idle", "Not firing"),
            Description: "Alert on slow tile renders.",
            Condition: new OperateAlertRuleCondition("tile_p95", "custom_op", "500", "45m"),
            DeliverySummary: "ops@example.com",
            DeliveryChannels: ["ops@example.com"],
            LastEvaluatedAt: "just now",
            ActiveIncidentCount: 0,
            DeliveryFailureCount: 0,
            ValidationMessages: []);

        using var ctx = new BunitContext();
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        ctx.Services.AddSingleton<IConsoleCapabilityManifest>(new ConsoleCapabilityManifest([ConsoleCapabilityKeys.RealtimeAlerting]));
        ctx.Services.AddSingleton<IOperateAlertRulesDataSource>(new StubAlertRulesSource(rule));
        ctx.Services.AddSingleton<IConsoleNotificationService>(new ConsoleNotificationService());

        var page = ctx.Render<OperateAlertRuleDetailPage>(p => p.Add(c => c.RuleId, "rule-42"));
        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-alert-rule-editor]")));

        var opSelect = page.Find("[data-rule-operator]");
        var winSelect = page.Find("[data-rule-window]");
        Assert.Equal("SELECT", opSelect.TagName);
        Assert.Equal("SELECT", winSelect.TagName);
        Assert.Contains("custom_op (custom)", opSelect.TextContent, StringComparison.Ordinal);
        Assert.Contains("45m (custom)", winSelect.TextContent, StringComparison.Ordinal);
        Assert.Contains("gte", opSelect.InnerHtml, StringComparison.Ordinal);
        Assert.Contains("5m", winSelect.InnerHtml, StringComparison.Ordinal);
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
        ctx.Services.AddSingleton<IConsoleGitOpsReleaseClient>(new EmptyReleaseClient());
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
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.JSInterop.SetupModule("./_content/Honua.Console.Shell/unsaved-changes-guard.js").Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        ctx.Services.AddSingleton<IStudioMapStyleCatalogDataSource>(new StubStyleCatalogSource());

        var page = ctx.Render<StudioStyleEditorPage>(p => p.Add(c => c.StyleId, "parcels"));
        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-style-visual-controls]")));

        Assert.DoesNotContain("ADR-0002", page.Markup, StringComparison.Ordinal);
        Assert.Equal(1, page.FindAll(".console-panel").Count);

        page.Find("[data-style-preset='amber']").Click();
        var updatedJson = page.Find("[data-style-content]").GetAttribute("value") ?? page.Find("[data-style-content]").TextContent;
        Assert.Contains("#d97706", updatedJson, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("#78350f", updatedJson, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class StubHealthSource(OpsHealthView view) : IOpsHealthDataSource
    {
        public Task<OperateSectionResult<OpsHealthView>> GetSnapshotAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(OperateSectionResult<OpsHealthView>.Allowed(view));

        public Task<OperateSectionResult<OpsHealthTrendView>> GetHistoryAsync(
            OpsHealthTrendRangeSelection selection, CancellationToken cancellationToken = default) =>
            Task.FromResult(OperateSectionResult<OpsHealthTrendView>.Denied(OperateSectionStatus.Unsupported, "Not supported."));
    }

    private sealed class StubMetricsSource(OperateMetricsSnapshot snapshot) : IOperateMetricsDataSource
    {
        public Task<OperateMetricsSnapshot> GetSnapshotAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(snapshot);
    }

    private sealed class StubShareSource(ShareAccessView share) : IShareAccessDataSource
    {
        public Task<ShareAccessLoad> LoadAsync(string itemId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ShareAccessLoad(share, []));

        public Task<ShareCommandResult> UpdateAccessTierAsync(string itemId, string accessTier, bool allowDependencyConflicts, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ShareCommandResult(share with { AccessTier = accessTier }, null, null, []));

        public Task<ShareCommandResult> PreviewDependenciesAsync(string itemId, string targetTier, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ShareCommandResult(share, null, new ShareDependencyClosureView(itemId, targetTier, true, []), []));

        public Task<ShareCommandResult> MintPublicLinkAsync(string itemId, DateTimeOffset? expiresAt, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ShareCommandResult(share, null, null, []));

        public Task<ShareCommandResult> RevokePublicLinkAsync(string itemId, string tokenId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ShareCommandResult(share, null, null, []));

        public Task<ShareCommandResult> SetEmbedAsync(string itemId, bool enabled, string? audience, bool allowDependencyConflicts, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ShareCommandResult(share, null, null, []));

        public Task<ShareCommandResult> MintEmbedTokenAsync(string itemId, string audience, int? ttlSeconds, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ShareCommandResult(share, null, null, []));
    }

    private sealed class StubCatalogClient : IConsoleCatalogClient
    {
        public List<CatalogListRequest> Requests { get; } = [];

        public Task<CatalogSearchResult> SearchAsync(CatalogListRequest request, CatalogReadContext context, CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            return Task.FromResult(new CatalogSearchResult(
                [new ConsoleContentSummary { Id = "item-1", Title = "Maui Parcels", Type = "map", Owner = "admin" }],
                new Dictionary<string, int>(StringComparer.Ordinal) { ["map"] = 1 },
                request));
        }

        public Task<CatalogItemReadResult> GetCatalogItemAsync(string idOrSlug, CatalogReadContext context, CancellationToken cancellationToken = default) =>
            Task.FromResult(CatalogItemReadResult.Denied(CatalogReadStatus.Missing, "Not found"));

        public Task<CatalogItemReadResult> GetOpenDataItemAsync(string idOrSlug, CancellationToken cancellationToken = default) =>
            Task.FromResult(CatalogItemReadResult.Denied(CatalogReadStatus.Missing, "Not found"));

        public Task<CatalogSearchResult> ListOpenDataItemsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new CatalogSearchResult([], new Dictionary<string, int>(StringComparer.Ordinal), new CatalogListRequest()));

        public Task<MapReadResult> GetMapAsync(string mapId, CatalogReadContext context, CancellationToken cancellationToken = default) =>
            Task.FromResult(MapReadResult.Denied(CatalogReadStatus.Missing, "Not found"));

        public Task<MapReadResult> GetDraftMapAsync(string sourceItemId, CatalogReadContext context, CancellationToken cancellationToken = default) =>
            Task.FromResult(MapReadResult.Denied(CatalogReadStatus.Missing, "Not found"));

        public Task<MapReadResult> AuthorizeEmbedAsync(string mapId, EmbedRouteOptions options, CancellationToken cancellationToken = default) =>
            Task.FromResult(MapReadResult.Denied(CatalogReadStatus.Missing, "Not found"));
    }

    private sealed class AuthenticatedCatalogResolver : IConsoleCatalogReadContextResolver
    {
        public Task<CatalogReadContext> ResolveAsync(string? publicLinkToken, CancellationToken cancellationToken = default) =>
            Task.FromResult(CatalogReadContext.Authenticated);
    }

    private sealed class StubSupportClient : IConsoleSupportTicketClient
    {
        public Task<SupportTicketResult> CreateTicketAsync(CreateSupportTicketRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(SupportTicketResult.Denied(OperateSectionStatus.Unavailable, "Offline"));

        public Task<SupportTicketResult> GetTicketAsync(string ticketId, CancellationToken cancellationToken = default) =>
            Task.FromResult(SupportTicketResult.Denied(OperateSectionStatus.Unavailable, "Offline"));
    }

    private sealed class NoopDeflectionLog : IConsoleSupportDeflectionLog
    {
        public void Deflected(SupportDeflectionActivity activity) { }
        public void ProceededToTicket(SupportDeflectionActivity activity, string ticketId) { }
    }

    private sealed class NoNetworkHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("No network calls expected.");
    }

    private sealed class EmptyKnowledgeBase : IConsoleSupportKnowledgeBase
    {
        public bool IsLoaded => false;
        public int RecordCount => 0;
        public IReadOnlyList<SupportKbMatch> Search(string query, int limit = 3) => [];
    }

    private sealed class StubAlertRulesSource(OperateAlertRuleDefinition rule) : IOperateAlertRulesDataSource
    {
        public Task<OperateAlertRulesView> GetRulesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new OperateAlertRulesView([]));

        public Task<OperateAlertRuleDetailView> GetRuleAsync(string ruleId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new OperateAlertRuleDetailView(rule));

        public Task<OperateAlertRuleSaveResult> SaveRuleAsync(OperateAlertRuleEdit edit, CancellationToken cancellationToken = default) =>
            Task.FromResult(new OperateAlertRuleSaveResult(rule));

        public Task<OperateAlertRuleTestResult> TestRuleAsync(OperateAlertRuleDraft draft, CancellationToken cancellationToken = default) =>
            Task.FromResult(new OperateAlertRuleTestResult(true, [], []));

        public Task<OperateAlertRuleTestResult> TestRuleAsync(OperateAlertRuleEdit edit, CancellationToken cancellationToken = default) =>
            Task.FromResult(new OperateAlertRuleTestResult(true, [], []));

        public Task<OperateAlertRuleSaveResult> CreateRuleAsync(OperateAlertRuleDraft draft, CancellationToken cancellationToken = default) =>
            Task.FromResult(new OperateAlertRuleSaveResult(rule));

        public Task<OperateAlertRuleSaveResult> SetRuleEnabledAsync(string ruleId, bool enabled, CancellationToken cancellationToken = default) =>
            Task.FromResult(new OperateAlertRuleSaveResult(rule with { Enabled = enabled }));
    }

    private sealed class EmptyReleaseClient : IConsoleGitOpsReleaseClient
    {
        public Task<OperateSectionResult<IReadOnlyList<GitOpsReleaseProposal>>> GetReleaseProposalsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(OperateSectionResult<IReadOnlyList<GitOpsReleaseProposal>>.Allowed([]));

        public Task<OperateSectionResult<GitOpsReleaseProposal>> GetReleaseProposalAsync(string releasePackageId, CancellationToken cancellationToken = default) =>
            Task.FromResult(OperateSectionResult<GitOpsReleaseProposal>.Denied(OperateSectionStatus.Unavailable, "n/a"));

        public Task<OperateSectionResult<GitOpsReleaseDetail>> GetReleaseDetailAsync(string releasePackageId, CancellationToken cancellationToken = default) =>
            Task.FromResult(OperateSectionResult<GitOpsReleaseDetail>.Denied(OperateSectionStatus.Unavailable, "n/a"));

        public Task<OperateSectionResult<GitOpsCoordinatedRelease>> GetCoordinatedReleaseAsync(string releasePackageId, CancellationToken cancellationToken = default) =>
            Task.FromResult(OperateSectionResult<GitOpsCoordinatedRelease>.Denied(OperateSectionStatus.Unavailable, "n/a"));
    }

    private sealed class StubStyleCatalogSource : IStudioMapStyleCatalogDataSource
    {
        public Task<StudioMapStyleCatalog> GetStyleCatalogAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(StudioMapStyleCatalog.Empty);

        public Task<HonuaAdminEndpointResult<HonuaOgcStylesheet>> GetStylesheetAsync(string styleId, HonuaOgcStyleEncoding encoding, CancellationToken cancellationToken = default) =>
            Task.FromResult(HonuaAdminEndpointResult<HonuaOgcStylesheet>.FromData(new(
                styleId,
                encoding,
                """{"version":8,"layers":[{"id":"parcels","type":"fill","paint":{"fill-color":"#0f766e","fill-outline-color":"#134e4a","fill-opacity":0.75}}]}""")
            {
                EntityTag = "\"v1\"",
                AuthorityBinding = "operator-binding"
            }));

        public Task<HonuaAdminEndpointResult<HonuaSharedStyleImpact>> GetSharedStyleImpactAsync(string styleId, CancellationToken cancellationToken = default) =>
            Task.FromResult(HonuaAdminEndpointResult<HonuaSharedStyleImpact>.FromData(
                new(styleId, 1, "\"v1\"", new string('a', 64), new string('b', 64), [], true) { ImpactComplete = true }));

        public Task<string?> CaptureAuthorityAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>("operator-binding");

        public Task<HonuaAdminEndpointResult<HonuaOgcStylesheet>> GetStylesheetBoundAsync(string styleId, HonuaOgcStyleEncoding encoding, string authorityBinding, CancellationToken cancellationToken = default) =>
            GetStylesheetAsync(styleId, encoding, cancellationToken);

        public Task<bool> IsAuthorityCurrentAsync(string binding, CancellationToken cancellationToken = default) =>
            Task.FromResult(binding == "operator-binding");

        public Task<HonuaAdminEndpointResult<HonuaSharedStyleImpact>> GetSharedStyleImpactBoundAsync(string styleId, string authorityBinding, CancellationToken cancellationToken = default) =>
            GetSharedStyleImpactAsync(styleId, cancellationToken);

        public Task<HonuaOgcStyleSaveResult> SaveStylesheetAsync(string styleId, HonuaOgcStyleEncoding encoding, string content, bool strict, CancellationToken cancellationToken = default) =>
            Task.FromResult(HonuaOgcStyleSaveResult.Ok([]));
    }
}
