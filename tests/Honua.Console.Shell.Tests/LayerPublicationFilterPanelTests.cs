using System.Net;
using System.Text;
using System.Text.Json;
using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Components.Operate;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Tests;

public sealed partial class LayerPublicationFilterPanelTests
{
    private const string ResourceId = "conn-1-layer-5";
    private const string PubPlanningId = "pub-planning-0";
    private const string PubPublicId = "pub-public-1";

    private static readonly OperateServiceLayer PlanningLayer =
        new(5, "Parcels", "Polygon", ResourceId, "parcels") { ServiceLayerIndex = new(0), ServiceName = "Planning" };
    private static readonly OperateServiceLayer PublicLayer =
        new(5, "Parcels", "Polygon", ResourceId, "parcels") { ServiceLayerIndex = new(1), ServiceName = "PublicMaps" };
    private static readonly OperateServiceDetail PlanningService =
        new("Planning", "Planning", "FeatureServer, Wfs20", "Running", "honua-server", [PlanningLayer], [], []);
    private static readonly OperateServiceDetail PublicService =
        new("PublicMaps", "Public Maps", "MapServer, Wms", "Running", "honua-server", [PublicLayer], [], []);
    private static HonuaAdminEndpointResult<HonuaAdminPublicationFilterResponse> FilterOk(string id, HonuaAdminPermanentFilter? filter = null) =>
        HonuaAdminEndpointResult<HonuaAdminPublicationFilterResponse>.FromData(new()
        {
            LayerId = id,
            ResourceId = "res-5",
            ServiceId = "svc-planning",
            PermanentFilter = filter,
        });

    [Fact]
    public void Resolver_MatchesExactServiceAndLayerIndexAndRejectsAmbiguousOrInvalidIds()
    {
        var matched = PublicationFilterTargetResolver.Resolve(
            [new OperateLayerExposure(PlanningService, PlanningLayer)],
            [
                new DiscoveryPublicationImpact(PubPlanningId, "planning", "0"),
                new DiscoveryPublicationImpact("other-pub", "Planning", "9"),
            ]);
        Assert.Null(matched.Error);
        var target = Assert.Single(matched.Targets);
        Assert.Equal(PubPlanningId, target.PublicationId);

        var ambiguous = PublicationFilterTargetResolver.Resolve(
            [new OperateLayerExposure(PlanningService, PlanningLayer)],
            [
                new DiscoveryPublicationImpact("pub-a", "Planning", "0"),
                new DiscoveryPublicationImpact("pub-b", "Planning", "0"),
            ]);
        Assert.Empty(ambiguous.Targets);
        Assert.Contains("Multiple published layer identifiers", ambiguous.Error, StringComparison.Ordinal);

        var invalid = PublicationFilterTargetResolver.Resolve(
            [new OperateLayerExposure(PlanningService, PlanningLayer)],
            [new DiscoveryPublicationImpact("bad\nid", "Planning", "0")]);
        Assert.Empty(invalid.Targets);
        Assert.Contains("invalid published layer identifier", invalid.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void RendersInheritedDatasetFilterAndActivePublicationQuery()
    {
        var filterClient = new StubPublicationFilterClient
        {
            GetResult = FilterOk(PubPlanningId, new() { Expression = "status = 'open'", Language = "cql2-text" }),
        };
        var discoveryClient = new StubDiscoveryClient(
            new DiscoveryPublicationImpact(PubPlanningId, "Planning", "0"));
        using var ctx = CreateContext(filterClient, discoveryClient, new StubDatasetFilterOp("tenant = 'maui'", "arcgis-sql"));

        var panel = RenderPanel(ctx, [new OperateLayerExposure(PlanningService, PlanningLayer)]);

        panel.WaitForAssertion(() => Assert.Contains("Active · cql2-text", panel.Find("[data-publication-filter-current]").TextContent, StringComparison.Ordinal));
        Assert.Equal("status = 'open'", panel.Find("[data-publication-filter-expression]").GetAttribute("value"));
        Assert.Contains("Inherited dataset filter (arcgis-sql): tenant = 'maui'", panel.Find("[data-publication-filter-dataset-context]").TextContent, StringComparison.Ordinal);
        Assert.Equal("Definition query expression", panel.Find("[data-publication-filter-expression]").GetAttribute("aria-label"));
        Assert.Equal("Definition query language", panel.Find("[data-publication-filter-language]").GetAttribute("aria-label"));
    }

    [Fact]
    public void SaveAndClear_SendExactContractPayloadsAndRequireConfirmationToClear()
    {
        var filterClient = new StubPublicationFilterClient
        {
            GetResult = FilterOk(PubPlanningId),
            UpdateHandler = (id, req) => FilterOk(id, req.PermanentFilter),
        };
        var discoveryClient = new StubDiscoveryClient(
            new DiscoveryPublicationImpact(PubPlanningId, "Planning", "0"));
        using var ctx = CreateContext(filterClient, discoveryClient);
        var unsaved = new List<int>();
        var panel = ctx.Render<LayerPublicationFilterPanel>(p => p
            .Add(c => c.StorageLayerId, 5)
            .Add(c => c.Exposures, [new OperateLayerExposure(PlanningService, PlanningLayer)])
            .Add(c => c.UnsavedCountChanged, count => unsaved.Add(count)));

        panel.WaitForAssertion(() => panel.Find("[data-publication-filter-expression]"));
        panel.Find("[data-publication-filter-language]").Change("cql2-text");
        panel.Find("[data-publication-filter-expression]").Input("  status = 'active'  ");
        Assert.Equal(2, unsaved.Last());

        panel.Find("[data-publication-filter-save]").Click();
        panel.WaitForAssertion(() => Assert.NotNull(panel.Find("[data-publication-filter-success]")));
        Assert.Equal(PubPlanningId, filterClient.Updates[0].LayerId);
        Assert.Equal("status = 'active'", filterClient.Updates[0].Request.PermanentFilter!.Expression);
        Assert.Equal("cql2-text", filterClient.Updates[0].Request.PermanentFilter!.Language);
        Assert.Equal(0, unsaved.Last());

        panel.Find("[data-publication-filter-clear]").Click();
        Assert.Single(filterClient.Updates);
        panel.Find("[data-console-confirm-accept]").Click();

        panel.WaitForAssertion(() => Assert.Equal(2, filterClient.Updates.Count));
        Assert.Null(filterClient.Updates[1].Request.PermanentFilter);
        panel.WaitForAssertion(() => Assert.NotNull(panel.Find("[data-publication-filter-none]")));
    }

    [Fact]
    public void BlankAndOversizedExpressions_ShowRoleAlertWithoutSendingRequest()
    {
        var filterClient = new StubPublicationFilterClient { GetResult = FilterOk(PubPlanningId) };
        var discoveryClient = new StubDiscoveryClient(
            new DiscoveryPublicationImpact(PubPlanningId, "Planning", "0"));
        using var ctx = CreateContext(filterClient, discoveryClient);
        var panel = RenderPanel(ctx, [new OperateLayerExposure(PlanningService, PlanningLayer)]);
        panel.WaitForAssertion(() => panel.Find("[data-publication-filter-expression]"));

        panel.Find("[data-publication-filter-expression]").Input("   ");
        panel.Find("[data-publication-filter-save]").Click();
        Assert.Contains("Enter a definition query expression", panel.Find("[role='alert'][data-publication-filter-error]").TextContent, StringComparison.Ordinal);

        panel.Find("[data-publication-filter-expression]").Input(new string('a', 4097));
        panel.Find("[data-publication-filter-save]").Click();
        Assert.Contains("4096 characters or fewer", panel.Find("[role='alert'][data-publication-filter-error]").TextContent, StringComparison.Ordinal);
        Assert.Empty(filterClient.Updates);
    }

    [Fact]
    public void ServerValidationRejection_ShowsVerbatimErrorInRoleAlertAndKeepsDraft()
    {
        var filterClient = new StubPublicationFilterClient
        {
            GetResult = HonuaAdminEndpointResult<HonuaAdminPublicationFilterResponse>.FromData(new()
            {
                LayerId = PubPlanningId,
                ResourceId = "res-5",
                ServiceId = "svc-planning",
                PermanentFilter = null,
            }),
            UpdateHandler = (_, _) => HonuaAdminEndpointResult<HonuaAdminPublicationFilterResponse>.FromIssue(
                new HonuaAdminEndpointIssue("Invalid", "PUT .../filter", "Permanent filter is invalid: Unknown field 'stattus'.", (int)HttpStatusCode.BadRequest))
        };
        var discoveryClient = new StubDiscoveryClient(
            new DiscoveryPublicationImpact(PubPlanningId, "Planning", "0"));
        using var ctx = CreateContext(filterClient, discoveryClient);
        var panel = RenderPanel(ctx, [new OperateLayerExposure(PlanningService, PlanningLayer)]);
        panel.WaitForAssertion(() => panel.Find("[data-publication-filter-expression]"));

        panel.Find("[data-publication-filter-expression]").Input("stattus = 'active'");
        panel.Find("[data-publication-filter-save]").Click();

        panel.WaitForAssertion(() =>
            Assert.Contains("Unknown field 'stattus'.", panel.Find("[role='alert'][data-publication-filter-error]").TextContent, StringComparison.Ordinal));
        Assert.Equal("stattus = 'active'", panel.Find("[data-publication-filter-expression]").GetAttribute("value"));
    }

    [Fact]
    public void DatasetFilterReadFailure_ShowsAlertInsteadOfFalseNoFilter()
    {
        var filterClient = new StubPublicationFilterClient { GetResult = FilterOk(PubPlanningId) };
        var discoveryClient = new StubDiscoveryClient(
            new DiscoveryPublicationImpact(PubPlanningId, "Planning", "0"));
        using var ctx = CreateContext(filterClient, discoveryClient, new FailingDatasetFilterOp("Backend timeout."));
        var panel = RenderPanel(ctx, [new OperateLayerExposure(PlanningService, PlanningLayer)]);

        panel.WaitForAssertion(() =>
        {
            var banner = panel.Find("[role='alert'][data-publication-filter-dataset-context]");
            Assert.Contains("could not be read", banner.TextContent, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void Reload_PreservesSelectedTarget_AndPerTargetErrorKeepsSelectorVisible()
    {
        var filterClient = new StubPublicationFilterClient
        {
            GetHandler = id => id == PubPublicId
                ? Task.FromResult(HonuaAdminEndpointResult<HonuaAdminPublicationFilterResponse>.FromIssue(
                    new HonuaAdminEndpointIssue("Unavailable", "GET", "Target 2 down.", 503)))
                : Task.FromResult(FilterOk(PubPlanningId, new() { Expression = "a = 1", Language = "arcgis-sql" })),
        };
        var discoveryClient = new StubDiscoveryClient(
            new DiscoveryPublicationImpact(PubPlanningId, "Planning", "0"),
            new DiscoveryPublicationImpact(PubPublicId, "PublicMaps", "1"));
        using var ctx = CreateContext(filterClient, discoveryClient);
        var panel = RenderPanel(ctx,
        [
            new OperateLayerExposure(PlanningService, PlanningLayer),
            new OperateLayerExposure(PublicService, PublicLayer),
        ]);

        panel.WaitForAssertion(() => panel.Find("[data-publication-filter-target]"));
        panel.Find("[data-publication-filter-target]").Change(PubPublicId);

        panel.WaitForAssertion(() =>
        {
            Assert.Contains("Target 2 down.", panel.Find("[data-publication-filter-load-error]").TextContent, StringComparison.Ordinal);
            Assert.Equal(PubPublicId, panel.Find("[data-publication-filter-target]").GetAttribute("value"));
        });

        panel.Find("[data-publication-filter-retry]").Click();
        panel.WaitForAssertion(() =>
            Assert.Equal(PubPublicId, panel.Find("[data-publication-filter-target]").GetAttribute("value")));

        panel.Find("[data-publication-filter-target]").Change(PubPlanningId);
        panel.WaitForAssertion(() => Assert.Equal("a = 1", panel.Find("[data-publication-filter-expression]").GetAttribute("value")));
        Assert.True(panel.Find("[data-publication-filter-save]").HasAttribute("disabled"));
    }

    [Fact]
    public async Task SwitchingPublishedLayer_IgnoresStaleLoadResponseFromPreviousTarget()
    {
        var firstRead = new TaskCompletionSource<HonuaAdminEndpointResult<HonuaAdminPublicationFilterResponse>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var filterClient = new StubPublicationFilterClient
        {
            GetHandler = id => id == PubPlanningId
                ? firstRead.Task
                : Task.FromResult(FilterOk(PubPublicId, new() { Expression = "public_flag = 1", Language = "arcgis-sql" })),
        };
        var discoveryClient = new StubDiscoveryClient(
            new DiscoveryPublicationImpact(PubPlanningId, "Planning", "0"),
            new DiscoveryPublicationImpact(PubPublicId, "PublicMaps", "1"));
        using var ctx = CreateContext(filterClient, discoveryClient);
        var panel = RenderPanel(ctx,
        [
            new OperateLayerExposure(PlanningService, PlanningLayer),
            new OperateLayerExposure(PublicService, PublicLayer),
        ]);

        panel.WaitForAssertion(() => panel.Find("[data-publication-filter-target]"));
        panel.Find("[data-publication-filter-target]").Change(PubPublicId);
        panel.WaitForAssertion(() => Assert.Equal("public_flag = 1", panel.Find("[data-publication-filter-expression]").GetAttribute("value")));

        await panel.InvokeAsync(() => firstRead.SetResult(FilterOk(PubPlanningId, new() { Expression = "stale = 1", Language = "arcgis-sql" })));

        Assert.Equal("public_flag = 1", panel.Find("[data-publication-filter-expression]").GetAttribute("value"));
    }

    [Fact]
    public void DiscoveryFailureOrUnboundClients_ShowHonestStatesWithoutFakeData()
    {
        using var unboundCtx = new BunitContext();
        unboundCtx.JSInterop.SetupModule("./_content/Honua.Console.Shell/console-confirm-dialog.js").Mode = JSRuntimeMode.Loose;
        var unboundPanel = RenderPanel(unboundCtx, [new OperateLayerExposure(PlanningService, PlanningLayer)]);
        Assert.NotNull(unboundPanel.Find("[data-publication-filter-unbound]"));

        using var failedCtx = CreateContext(
            new StubPublicationFilterClient(),
            new StubDiscoveryClient(error: "Discovery metadata unavailable."));
        var failedPanel = RenderPanel(failedCtx, [new OperateLayerExposure(PlanningService, PlanningLayer)]);
        failedPanel.WaitForAssertion(() =>
            Assert.Contains("Discovery metadata unavailable.", failedPanel.Find("[role='alert'][data-publication-filter-load-error]").TextContent, StringComparison.Ordinal));
        Assert.NotNull(failedPanel.Find("[data-publication-filter-retry]"));
    }

    [Fact]
    public async Task HttpClient_EscapesPublicationIdAndSerializesNullClearContract()
    {
        var captured = new List<(HttpMethod Method, string Path, string? Body)>();
        var handler = new RecordingHandler(async request =>
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync();
            captured.Add((request.Method, request.RequestUri!.AbsolutePath, body));
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"success":true,"data":{"layerId":"pub/1","resourceId":"res-5","serviceId":"svc-1","permanentFilter":null}}""",
                    Encoding.UTF8,
                    "application/json")
            };
        });
        var baseUri = new Uri("https://honua.test");
        var client = new HonuaAdminOperateHttpClient(new HttpClient(handler) { BaseAddress = baseUri }, new HonuaAdminOperateClientOptions(baseUri, "key"));

        var result = await client.UpdatePublicationFilterAsync("pub/1", new HonuaAdminLayerFilterUpdate { PermanentFilter = null });

        Assert.NotNull(result.Data);
        Assert.Equal("pub/1", result.Data!.LayerId);
        Assert.Null(result.Data.PermanentFilter);
        var call = Assert.Single(captured);
        Assert.Equal(HttpMethod.Put, call.Method);
        Assert.Equal("/api/v1/admin/metadata/published-layers/pub%2F1/filter", call.Path);
        using var json = JsonDocument.Parse(call.Body!);
        Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("permanentFilter").ValueKind);
    }
}
