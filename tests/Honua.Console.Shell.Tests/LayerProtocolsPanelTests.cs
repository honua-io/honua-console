using System.Net;
using System.Text;
using System.Text.Json;
using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Components.Operate;
using Honua.Console.Shell.Models;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Tests;

public sealed class LayerProtocolsPanelTests
{
    private const string ResourceId = "conn-1-layer-5";

    private static readonly OperateServiceLayer ParcelsLayer =
        new(5, "Parcels", "Polygon", ResourceId, "parcels") { ServiceLayerIndex = new(0), ServiceName = "Planning" };
    private static readonly OperateServiceDetail PlanningService =
        new("Planning", "Planning", "FeatureServer, MapServer, Wfs20", "Running", "honua-server", [ParcelsLayer], [], []);
    private static readonly OperateServiceDetail PublicService =
        new("PublicMaps", "Public Maps", "MapServer, Wms", "Running", "honua-server", [ParcelsLayer], [], []);
    private sealed record ProtoSnapshot(string Service, string[] ServiceProtocols, IReadOnlyList<string> Disabled, string[] Effective);

    private static HonuaAdminEndpointResult<HonuaAdminLayerProtocolsResponse> ProtoOk(ProtoSnapshot snapshot) =>
        HonuaAdminEndpointResult<HonuaAdminLayerProtocolsResponse>.FromData(new()
        {
            ServiceName = snapshot.Service,
            ServiceLayerIndex = 0,
            ServiceProtocols = snapshot.ServiceProtocols,
            DisabledProtocols = snapshot.Disabled,
            EffectiveProtocols = snapshot.Effective,
        });

    [Fact]
    public void RendersServiceProtocolsWithEffectiveCountAndAccessibleLabels()
    {
        using var ctx = CreateContext(new StubProtocolsClient
        {
            GetResult = ProtoOk(new("Planning", ["FeatureServer", "Wfs20", "OgcFeatures"], ["Wfs20"], ["FeatureServer", "OgcFeatures"]))
        });

        var panel = RenderPanel(ctx, [new OperateLayerExposure(PlanningService, ParcelsLayer)]);

        panel.WaitForAssertion(() => Assert.Contains("2 of 3 service protocols enabled", panel.Find("[data-layer-protocols-summary]").TextContent, StringComparison.Ordinal));
        Assert.False(panel.Find("[data-layer-protocol-toggle='Wfs20']").HasAttribute("checked"));
        Assert.True(panel.Find("[data-layer-protocol-toggle='FeatureServer']").HasAttribute("checked"));
        Assert.Equal("Disabled on this layer", panel.Find("[data-layer-protocol-status='Wfs20']").TextContent.Trim());
        Assert.Equal("Enabled", panel.Find("[data-layer-protocol-status='OgcFeatures']").TextContent.Trim());
        Assert.Equal("Enable WFS for this layer", panel.Find("[data-layer-protocol-toggle='Wfs20']").GetAttribute("aria-label"));
        Assert.True(panel.Find("[data-layer-protocols-save]").HasAttribute("disabled"));
    }

    [Fact]
    public void TogglingOffProtocolAndSaving_SendsPutPayloadAndUpdatesFromServerResponse()
    {
        var client = new StubProtocolsClient
        {
            GetResult = ProtoOk(new("Planning", ["FeatureServer", "OgcFeatures", "Wfs20"], [], ["FeatureServer", "OgcFeatures", "Wfs20"])),
            UpdateHandler = (_, req) => ProtoOk(new("Planning", ["FeatureServer", "OgcFeatures", "Wfs20"], req.DisabledProtocols, ["FeatureServer", "OgcFeatures"]))
        };
        using var ctx = CreateContext(client);
        var unsaved = new List<int>();
        var panel = ctx.Render<LayerProtocolsPanel>(p => p
            .Add(c => c.Exposures, [new OperateLayerExposure(PlanningService, ParcelsLayer)])
            .Add(c => c.UnsavedCountChanged, count => unsaved.Add(count)));

        panel.WaitForAssertion(() => panel.Find("[data-layer-protocol-toggle='Wfs20']"));
        panel.Find("[data-layer-protocol-toggle='Wfs20']").Change(false);

        Assert.Equal("Will disable", panel.Find("[data-layer-protocol-status='Wfs20']").TextContent.Trim());
        Assert.Contains("2 after saving", panel.Find("[data-layer-protocols-summary]").TextContent, StringComparison.Ordinal);
        Assert.Equal(1, unsaved.Last());
        Assert.False(panel.Find("[data-layer-protocols-save]").HasAttribute("disabled"));

        panel.Find("[data-layer-protocols-save]").Click();

        panel.WaitForAssertion(() => Assert.NotNull(panel.Find("[data-layer-protocols-success]")));
        var sent = Assert.Single(client.Updates);
        Assert.Equal("Planning", sent.Target.ServiceName);
        Assert.Equal(0, sent.Target.ServiceLayerIndex.Value);
        Assert.Equal(["Wfs20"], sent.Request.DisabledProtocols);
        Assert.Equal(0, unsaved.Last());
        Assert.Contains("2 of 3 service protocols enabled", panel.Find("[data-layer-protocols-summary]").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void DisablingAllProtocols_ShowsWarningBannerAndPreservesSaveControl()
    {
        using var ctx = CreateContext(new StubProtocolsClient
        {
            GetResult = ProtoOk(new("Planning", ["Wfs20"], [], ["Wfs20"]))
        });

        var panel = RenderPanel(ctx, [new OperateLayerExposure(PlanningService, ParcelsLayer)]);
        panel.WaitForAssertion(() => panel.Find("[data-layer-protocol-toggle='Wfs20']"));
        panel.Find("[data-layer-protocol-toggle='Wfs20']").Change(false);

        Assert.NotNull(panel.Find("[data-layer-protocols-all-off]"));
        Assert.False(panel.Find("[data-layer-protocols-save]").HasAttribute("disabled"));
    }

    [Fact]
    public void PreservesInactiveServiceDisabledOverridesUnlessExplicitlyRemoved()
    {
        var client = new StubProtocolsClient
        {
            GetResult = ProtoOk(new("Planning", ["FeatureServer", "Wfs20"], ["OData"], ["FeatureServer", "Wfs20"])),
            UpdateHandler = (_, req) => ProtoOk(new("Planning", ["FeatureServer", "Wfs20"], req.DisabledProtocols, ["FeatureServer"]))
        };
        using var ctx = CreateContext(client);
        var panel = RenderPanel(ctx, [new OperateLayerExposure(PlanningService, ParcelsLayer)]);
        panel.WaitForAssertion(() => panel.Find("[data-layer-protocols-inactive]"));

        panel.Find("[data-layer-protocol-toggle='Wfs20']").Change(false);
        panel.Find("[data-layer-protocols-save]").Click();

        panel.WaitForAssertion(() => Assert.Single(client.Updates));
        Assert.Equal(["Wfs20", "OData"], client.Updates[0].Request.DisabledProtocols);
    }

    [Fact]
    public void Conflict409_ShowsRoleAlertBlocksBlindOverwriteAndReloadsFreshSnapshot()
    {
        var (client, reads) = CreateConflictClient();
        using var ctx = CreateContext(client);
        var panel = RenderPanel(ctx, [new OperateLayerExposure(PlanningService, ParcelsLayer)]);
        panel.WaitForAssertion(() => panel.Find("[data-layer-protocol-toggle='Wfs20']"));

        panel.Find("[data-layer-protocol-toggle='Wfs20']").Change(false);
        panel.Find("[data-layer-protocols-save]").Click();

        panel.WaitForAssertion(() =>
        {
            var alert = panel.Find("[role='alert'][data-layer-protocols-error]");
            Assert.Contains("Layer metadata changed concurrently.", alert.TextContent, StringComparison.Ordinal);
        });
        Assert.True(panel.Find("[data-layer-protocols-save]").HasAttribute("disabled"));
        Assert.False(panel.Find("[data-layer-protocol-toggle='Wfs20']").HasAttribute("checked"));

        panel.Find("[data-layer-protocols-reload]").Click();
        panel.WaitForAssertion(() =>
        {
            Assert.Equal(2, reads());
            Assert.False(panel.Find("[data-layer-protocol-toggle='FeatureServer']").HasAttribute("checked"));
            Assert.True(panel.Find("[data-layer-protocol-toggle='Wfs20']").HasAttribute("checked"));
        });
    }

    private static (StubProtocolsClient Client, Func<int> Reads) CreateConflictClient()
    {
        var reads = 0;
        var client = new StubProtocolsClient
        {
            GetHandler = (_, _) =>
            {
                reads++;
                var disabled = reads == 1 ? Array.Empty<string>() : ["FeatureServer"];
                var effective = reads == 1 ? new[] { "FeatureServer", "Wfs20" } : ["Wfs20"];
                return Task.FromResult(ProtoOk(new("Planning", ["FeatureServer", "Wfs20"], disabled, effective)));
            },
            UpdateHandler = (_, _) => HonuaAdminEndpointResult<HonuaAdminLayerProtocolsResponse>.FromIssue(
                new HonuaAdminEndpointIssue("Conflict", "PUT .../protocols", "Layer metadata changed concurrently. Reload and retry.", (int)HttpStatusCode.Conflict))
        };
        return (client, () => reads);
    }

    [Fact]
    public void LoadFailure_ShowsRoleAlertWithRetryAndZeroFakeData()
    {
        var client = new StubProtocolsClient
        {
            GetResult = HonuaAdminEndpointResult<HonuaAdminLayerProtocolsResponse>.FromIssue(
                new HonuaAdminEndpointIssue("Unavailable", "GET .../protocols", "Service 'Planning' not found.", (int)HttpStatusCode.NotFound))
        };
        using var ctx = CreateContext(client);
        var panel = RenderPanel(ctx, [new OperateLayerExposure(PlanningService, ParcelsLayer)]);

        panel.WaitForAssertion(() =>
        {
            var alert = panel.Find("[role='alert'][data-layer-protocols-load-error]");
            Assert.Contains("Service 'Planning' not found.", alert.TextContent, StringComparison.Ordinal);
        });
        Assert.Empty(panel.FindAll("[data-layer-protocol-toggle]"));
        Assert.NotNull(panel.Find("[data-layer-protocols-retry]"));
    }

    [Fact]
    public void ThrownExceptionDuringSave_IsCaughtAndShownInRoleAlert()
    {
        var client = new StubProtocolsClient
        {
            GetResult = ProtoOk(new("Planning", ["FeatureServer", "Wfs20"], [], ["FeatureServer", "Wfs20"])),
            UpdateException = new HttpRequestException("Connection dropped.")
        };
        using var ctx = CreateContext(client);
        var panel = RenderPanel(ctx, [new OperateLayerExposure(PlanningService, ParcelsLayer)]);
        panel.WaitForAssertion(() => panel.Find("[data-layer-protocol-toggle='Wfs20']"));

        panel.Find("[data-layer-protocol-toggle='Wfs20']").Change(false);
        panel.Find("[data-layer-protocols-save]").Click();

        panel.WaitForAssertion(() =>
            Assert.Contains("Connection dropped.", panel.Find("[role='alert'][data-layer-protocols-error]").TextContent, StringComparison.Ordinal));
    }

    [Fact]
    public async Task MultiServiceSelector_DistinguishesSameServiceIndexesAndIgnoresStaleLoad()
    {
        var firstRead = new TaskCompletionSource<HonuaAdminEndpointResult<HonuaAdminLayerProtocolsResponse>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var client = new StubProtocolsClient
        {
            GetHandler = (serviceName, idx) => serviceName == "Planning" && idx.Value == 0
                ? firstRead.Task
                : Task.FromResult(ProtoOk(new(serviceName, ["MapServer", "Wms"], ["Wms"], ["MapServer"])))
        };
        using var ctx = CreateContext(client);
        var secondPlanningLayer = ParcelsLayer with { ServiceLayerIndex = new(3) };
        var panel = RenderPanel(ctx,
        [
            new OperateLayerExposure(PlanningService, ParcelsLayer),
            new OperateLayerExposure(PlanningService, secondPlanningLayer),
            new OperateLayerExposure(PublicService, ParcelsLayer),
        ]);

        var options = panel.FindAll("[data-layer-protocols-service] option").Select(o => o.GetAttribute("value")).ToArray();
        Assert.Equal(["Planning::0", "Planning::3", "PublicMaps::0"], options);

        panel.Find("[data-layer-protocols-service]").Change("Planning::3");
        panel.WaitForAssertion(() => Assert.NotNull(panel.Find("[data-layer-protocol-toggle='Wms']")));

        await panel.InvokeAsync(() => firstRead.SetResult(ProtoOk(new("Planning", ["FeatureServer"], [], ["FeatureServer"]))));

        Assert.NotNull(panel.Find("[data-layer-protocol-toggle='Wms']"));
        Assert.Empty(panel.FindAll("[data-layer-protocol-toggle='FeatureServer']"));
    }

    [Fact]
    public void ResetRestoresBaselineAndClearsUnsavedCount()
    {
        using var ctx = CreateContext(new StubProtocolsClient
        {
            GetResult = ProtoOk(new("Planning", ["FeatureServer", "Wfs20"], [], ["FeatureServer", "Wfs20"]))
        });
        var unsaved = new List<int>();
        var panel = ctx.Render<LayerProtocolsPanel>(p => p
            .Add(c => c.Exposures, [new OperateLayerExposure(PlanningService, ParcelsLayer)])
            .Add(c => c.UnsavedCountChanged, count => unsaved.Add(count)));

        panel.WaitForAssertion(() => panel.Find("[data-layer-protocol-toggle='Wfs20']"));
        panel.Find("[data-layer-protocol-toggle='Wfs20']").Change(false);
        Assert.Equal(1, unsaved.Last());

        panel.Find("[data-layer-protocols-reset]").Click();
        Assert.True(panel.Find("[data-layer-protocol-toggle='Wfs20']").HasAttribute("checked"));
        Assert.Equal(0, unsaved.Last());
    }

    [Fact]
    public void UnboundOrMissingLayerIndex_ShowsHonestNeutralNotice()
    {
        using var unboundCtx = new BunitContext();
        unboundCtx.JSInterop.Mode = JSRuntimeMode.Loose;
        var unboundPanel = RenderPanel(unboundCtx, [new OperateLayerExposure(PlanningService, ParcelsLayer)]);
        Assert.NotNull(unboundPanel.Find("[data-layer-protocols-unbound]"));

        using var noIndexCtx = CreateContext(new StubProtocolsClient());
        var layerWithoutIndex = ParcelsLayer with { ServiceLayerIndex = null };
        var noIndexPanel = RenderPanel(noIndexCtx, [new OperateLayerExposure(PlanningService, layerWithoutIndex)]);
        Assert.NotNull(noIndexPanel.Find("[data-layer-protocols-no-exposure]"));
    }

    [Fact]
    public async Task HttpClient_SerializesExactCamelCasePayloadAndParsesResponse()
    {
        var captured = new List<(HttpMethod Method, string Path, string? Body)>();
        var handler = new RecordingHandler(async request =>
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync();
            captured.Add((request.Method, request.RequestUri!.AbsolutePath, body));
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"success":true,"data":{"serviceName":"Planning/Main","serviceLayerIndex":2,"serviceProtocols":["FeatureServer","Wfs20"],"disabledProtocols":["Wfs20"],"effectiveProtocols":["FeatureServer"]}}""",
                    Encoding.UTF8,
                    "application/json")
            };
        });
        var baseUri = new Uri("https://honua.test");
        var client = new HonuaAdminOperateHttpClient(new HttpClient(handler) { BaseAddress = baseUri }, new HonuaAdminOperateClientOptions(baseUri, "key"));

        var result = await client.UpdateLayerProtocolsAsync(
            new HonuaAdminLayerProtocolsTarget("Planning/Main", new ServiceLayerIndex(2)),
            new HonuaAdminUpdateLayerProtocolsRequest { DisabledProtocols = ["Wfs20"] });

        Assert.NotNull(result.Data);
        Assert.Equal(["Wfs20"], result.Data!.DisabledProtocols);
        Assert.Equal(["FeatureServer"], result.Data.EffectiveProtocols);
        var call = Assert.Single(captured);
        Assert.Equal(HttpMethod.Put, call.Method);
        Assert.Equal("/api/v1/admin/services/Planning%2FMain/layers/2/protocols", call.Path);
        using var json = JsonDocument.Parse(call.Body!);
        Assert.Equal("Wfs20", json.RootElement.GetProperty("disabledProtocols")[0].GetString());
    }

    private static IRenderedComponent<LayerProtocolsPanel> RenderPanel(BunitContext ctx, IReadOnlyList<OperateLayerExposure> exposures) =>
        ctx.Render<LayerProtocolsPanel>(p => p.Add(c => c.Exposures, exposures));

    private static BunitContext CreateContext(IHonuaLayerProtocolsClient client)
    {
        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton(client);
        return ctx;
    }

    private sealed class StubProtocolsClient : IHonuaLayerProtocolsClient
    {
        public HonuaAdminEndpointResult<HonuaAdminLayerProtocolsResponse> GetResult { get; init; } =
            HonuaAdminEndpointResult<HonuaAdminLayerProtocolsResponse>.FromIssue(
                new HonuaAdminEndpointIssue("Unavailable", "GET", "Not configured."));

        public Func<string, ServiceLayerIndex, Task<HonuaAdminEndpointResult<HonuaAdminLayerProtocolsResponse>>>? GetHandler { get; init; }

        public Func<HonuaAdminLayerProtocolsTarget, HonuaAdminUpdateLayerProtocolsRequest, HonuaAdminEndpointResult<HonuaAdminLayerProtocolsResponse>>? UpdateHandler { get; init; }

        public Exception? UpdateException { get; init; }

        public List<(HonuaAdminLayerProtocolsTarget Target, HonuaAdminUpdateLayerProtocolsRequest Request)> Updates { get; } = [];

        public Task<HonuaAdminEndpointResult<HonuaAdminLayerProtocolsResponse>> GetLayerProtocolsAsync(
            string serviceName, ServiceLayerIndex serviceLayerIndex, CancellationToken cancellationToken = default) =>
            GetHandler is not null ? GetHandler(serviceName, serviceLayerIndex) : Task.FromResult(GetResult);

        public Task<HonuaAdminEndpointResult<HonuaAdminLayerProtocolsResponse>> UpdateLayerProtocolsAsync(
            HonuaAdminLayerProtocolsTarget target, HonuaAdminUpdateLayerProtocolsRequest request, CancellationToken cancellationToken = default)
        {
            Updates.Add((target, request));
            if (UpdateException is not null) throw UpdateException;
            return Task.FromResult(UpdateHandler is not null
                ? UpdateHandler(target, request)
                : HonuaAdminEndpointResult<HonuaAdminLayerProtocolsResponse>.FromIssue(
                    new HonuaAdminEndpointIssue("Unavailable", "PUT", "Not configured.")));
        }
    }

    private sealed class RecordingHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            respond(request);
    }
}
