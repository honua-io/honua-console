using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.IntegrationTests;

public sealed class OperateLayerStyleOverrideServerTests
{
    private const string ResourceId = "conn-1-layer-1";
    private static readonly Uri BaseAddress = new("https://honua.test");

    [Fact]
    public async Task GetOverrides_ResolvesLayerId_AndLoadsPopupAndDrawingInfo()
    {
        var requests = new List<(HttpMethod Method, string? Path)>();
        var layers = new FakeLayersSource(1, ResourceId, "e2e_src_fs", "E2E Source");
        var source = new ServerOperateLayerStyleOverrideDataSource(
            layers,
            CreateClient(request =>
            {
                requests.Add((request.Method, request.RequestUri?.AbsolutePath));
                if (request.RequestUri!.AbsolutePath.EndsWith("/popup-info", StringComparison.Ordinal))
                {
                    return OkDocument(1, JsonDocument.Parse("""{"title":"{name}","fieldInfos":[{"fieldName":"name","label":"Name","visible":true}]}""").RootElement);
                }

                return OkDocument(1, JsonDocument.Parse("""{"renderer":{"type":"uniqueValue","field1":"name","uniqueValueInfos":[{"value":"a","label":"A"}]}}""").RootElement);
            }));

        var view = await source.GetOverridesAsync(ResourceId);

        Assert.Equal([ResourceId], layers.ScopedReads);
        Assert.Null(view.BindingState);
        Assert.Equal(1, view.LayerId);
        Assert.Equal(ResourceId, view.CanonicalResourceId);
        var layer = Assert.Single(view.Layers);
        Assert.Equal("1", layer.LayerId);
        Assert.Equal("E2E Source", layer.LayerName);
        Assert.Contains("\"title\"", layer.PopupInfoJson!, StringComparison.Ordinal);
        Assert.Contains("\"fieldName\": \"name\"", layer.PopupInfoJson!, StringComparison.Ordinal); // pretty-printed
        Assert.Contains("\"uniqueValue\"", layer.DrawingInfoJson!, StringComparison.Ordinal);

        Assert.Contains(requests, r => r.Method == HttpMethod.Get && r.Path == "/api/v1/admin/metadata/layers/1/popup-info");
        Assert.Contains(requests, r => r.Method == HttpMethod.Get && r.Path == "/api/v1/admin/metadata/layers/1/drawing-info");
    }

    [Fact]
    public async Task GetOverrides_WithoutAStoredDrawing_ReadsTheServedLayerDrawingAtItsPublicPath()
    {
        var paths = new List<string>();
        HttpResponseMessage Respond(HttpRequestMessage request)
        {
            paths.Add(request.RequestUri!.AbsolutePath);
            return request.RequestUri.AbsolutePath == "/base/rest/services/Water/streams/FeatureServer/3"
                ? new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"id":3,"drawingInfo":{"renderer":{"type":"simple","symbol":{"type":"esriSMS","size":6}}}}""")
                }
                : OkDocument(1, null);
        }

        var source = new ServerOperateLayerStyleOverrideDataSource(
            new FakeLayersSource(1, ResourceId, "e2e_src_fs", "E2E Source") { ServiceLayerIndex = 3, FolderName = "Water", PublicName = "streams" },
            CreateClient(Respond),
            CreateFeatureServer(Respond));

        var layer = Assert.Single((await source.GetOverridesAsync(ResourceId)).Layers);

        Assert.Contains("/base/rest/services/Water/streams/FeatureServer/3", paths);
        Assert.Equal(string.Empty, layer.DrawingInfoJson);
        Assert.Contains("\"size\": 6", layer.ServedDrawingInfoJson!, StringComparison.Ordinal);
        Assert.Equal(layer.ServedDrawingInfoJson, layer.DrawingBaselineJson);
    }

    [Fact]
    public async Task GetOverrides_WithAStoredDrawing_DoesNotReadTheServedLayer()
    {
        var paths = new List<string>();
        var stored = JsonDocument.Parse("""{"renderer":{"type":"simple"}}""").RootElement;
        HttpResponseMessage Respond(HttpRequestMessage request)
        {
            paths.Add(request.RequestUri!.AbsolutePath);
            return OkDocument(1, request.RequestUri.AbsolutePath.EndsWith("/drawing-info", StringComparison.Ordinal) ? stored : null);
        }

        var source = new ServerOperateLayerStyleOverrideDataSource(
            new FakeLayersSource(1, ResourceId, "e2e_src_fs", "E2E Source") { ServiceLayerIndex = 3 },
            CreateClient(Respond),
            CreateFeatureServer(Respond));

        var layer = Assert.Single((await source.GetOverridesAsync(ResourceId)).Layers);

        Assert.DoesNotContain(paths, path => path.Contains("/rest/services/", StringComparison.Ordinal));
        Assert.Equal(layer.DrawingInfoJson, layer.DrawingBaselineJson);
    }

    [Fact]
    public async Task GetOverrides_AFailedServedReadStartsFromTheStyleOfTheLayer()
    {
        var view = await OverridesWithoutAFeatureServerAsync("""{"success":true,"data":{"drawingInfo":{"renderer":{"type":"simple","symbol":{"type":"esriSFS"}}}}}""");

        Assert.Contains("esriSFS", Assert.Single(view.Layers).DrawingBaselineJson, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("""{"success":true,"data":{"drawingInfo":null}}""")]
    public async Task GetOverrides_ADrawingThatCannotBeReadIsReportedAsUnread(string? layerStyle)
    {
        var view = await OverridesWithoutAFeatureServerAsync(layerStyle);

        Assert.Null(view.BindingState);
        Assert.True(Assert.Single(view.Layers).DrawingUnread);
    }

    private static Task<OperateLayerStyleOverrideView> OverridesWithoutAFeatureServerAsync(string? layerStyle)
    {
        HttpResponseMessage Respond(HttpRequestMessage request) => request.RequestUri!.AbsolutePath switch
        {
            var path when path.Contains("/rest/services/", StringComparison.Ordinal) => new HttpResponseMessage(HttpStatusCode.Unauthorized),
            var path when !path.EndsWith("/style", StringComparison.Ordinal) => OkDocument(1, null),
            _ => layerStyle is null
                ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                : JsonResponse(layerStyle)
        };

        return new ServerOperateLayerStyleOverrideDataSource(
            new FakeLayersSource(1, ResourceId, "e2e_src_fs", "E2E Source") { ServiceLayerIndex = 3 },
            CreateClient(Respond),
            CreateFeatureServer(Respond)).GetOverridesAsync(ResourceId);
    }

    [Theory]
    [InlineData(3, "[10,20,30,255]")]
    [InlineData(0, "[45,105,165,64]")]
    public async Task GetOverrides_ADefaultRendererIsUsedOnlyForALayerWithoutAStyle(int styleVersion, string expectedColor)
    {
        var view = await OverridesAsync(
            """{"drawingInfo":{"renderer":{"type":"simple","label":"","symbol":{"type":"esriSFS","color":[45,105,165,64]}},"transparency":0,"labelingInfo":null}}""",
            JsonResponse($$$"""{"success":true,"data":{"styleVersion":{{{styleVersion}}},"drawingInfo":{"renderer":{"type":"simple","symbol":{"type":"esriSFS","color":[10,20,30,255] } } } } }"""));

        Assert.Contains(expectedColor, Compact(Assert.Single(view.Layers).DrawingBaselineJson), StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetOverrides_ADrawingThatDiffersFromTheStyleInItsLabelsOnlyStartsFromTheStyle()
    {
        var view = await OverridesAsync(
            """{"drawingInfo":{"renderer":{"type":"simple","symbol":{"type":"esriSFS","color":[10,20,30,255]}},"labelingInfo":[]}}""",
            JsonResponse("""{"success":true,"data":{"styleVersion":3,"drawingInfo":{"renderer":{"type":"simple","symbol":{"type":"esriSFS","color":[10,20,30,255]}},"labelingInfo":[{"labelExpression":"[NAME]"}]}}}"""));

        Assert.Contains("[NAME]", Assert.Single(view.Layers).DrawingBaselineJson, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("null", HttpStatusCode.ServiceUnavailable)]
    [InlineData("[]", HttpStatusCode.NotFound)]
    [InlineData("""[{"labelExpression":"[NAME]"}]""", HttpStatusCode.ServiceUnavailable)]
    public async Task GetOverrides_ADrawingIsUnreadWhenTheStyleReadFails(string labels, HttpStatusCode styleStatus)
    {
        var view = await OverridesAsync(FeatureLayerWithLabels(labels), new HttpResponseMessage(styleStatus));

        Assert.True(Assert.Single(view.Layers).DrawingUnread);
    }

    private static string FeatureLayerWithLabels(string labels) =>
        $$$"""{"drawingInfo":{"renderer":{"type":"simple","symbol":{"type":"esriSFS","color":[10,20,30,255] } },"labelingInfo":{{{labels}}} } }""";

    private static string Compact(string json) => string.Concat(json.Where(character => !char.IsWhiteSpace(character)));

    private static Task<OperateLayerStyleOverrideView> OverridesAsync(string featureLayer, HttpResponseMessage layerStyle)
    {
        HttpResponseMessage Respond(HttpRequestMessage request) => request.RequestUri!.AbsolutePath switch
        {
            var path when path.Contains("/rest/services/", StringComparison.Ordinal) => JsonResponse(featureLayer),
            var path when path.EndsWith("/style", StringComparison.Ordinal) => layerStyle,
            _ => OkDocument(1, null)
        };

        return new ServerOperateLayerStyleOverrideDataSource(
            new FakeLayersSource(1, ResourceId, "e2e_src_fs", "E2E Source") { ServiceLayerIndex = 3 },
            CreateClient(Respond),
            CreateFeatureServer(Respond)).GetOverridesAsync(ResourceId);
    }

    [Theory]
    [InlineData("{}", null, "popup-info")]
    [InlineData(null, "{}", "drawing-info")]
    public async Task SaveOverride_SendsOnlyTheChangedDocument(string? popup, string? drawing, string expected)
    {
        var writes = new List<string>();
        var source = new ServerOperateLayerStyleOverrideDataSource(
            new FakeLayersSource(1, ResourceId, "e2e_src_fs", "E2E Source"),
            CreateClient(request =>
            {
                writes.Add(request.RequestUri!.Segments[^1]);
                return OkDocument(1, null);
            }));

        await source.SaveOverrideAsync(new OperateLayerStyleOverrideEdit(ResourceId, LayerId: "1", PopupInfoJson: popup, DrawingInfoJson: drawing));

        Assert.Equal([expected], writes);
    }

    [Fact]
    public async Task SaveOverride_IssuesPutsWithExactServerBodies()
    {
        var bodies = new Dictionary<string, string>(StringComparer.Ordinal);
        var layers = new FakeLayersSource(1, ResourceId, "e2e_src_fs", "E2E Source");
        var source = new ServerOperateLayerStyleOverrideDataSource(
            layers,
            CreateClient(request =>
            {
                var path = request.RequestUri!.AbsolutePath;
                bodies[path] = request.Content?.ReadAsStringAsync().GetAwaiter().GetResult() ?? string.Empty;
                return OkDocument(1, null);
            }));

        var edit = new OperateLayerStyleOverrideEdit(
            ResourceId,
            LayerId: "1",
            PopupInfoJson: """{"title":"{name}","fieldInfos":[{"fieldName":"name","label":"Name","visible":true}]}""",
            DrawingInfoJson: """{"renderer":{"type":"uniqueValue","field1":"name","uniqueValueInfos":[{"value":"a","label":"A"}]}}""");

        var result = await source.SaveOverrideAsync(edit);

        Assert.Equal([ResourceId], layers.ScopedReads);
        Assert.True(result.Succeeded);
        Assert.Null(result.BindingState);

        var popupBody = bodies["/api/v1/admin/metadata/layers/1/popup-info"];
        Assert.Contains("\"title\":\"{name}\"", popupBody, StringComparison.Ordinal);
        Assert.Contains("\"fieldName\":\"name\"", popupBody, StringComparison.Ordinal);

        var drawingBody = bodies["/api/v1/admin/metadata/layers/1/drawing-info"];
        Assert.Contains("\"renderer\":", drawingBody, StringComparison.Ordinal);
        Assert.Contains("\"type\":\"uniqueValue\"", drawingBody, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"renderer":{"type":"heatmap","field":"weight"}}""")]
    [InlineData("""{"transparency":20}""")]
    [InlineData("""{"renderer":{"type":"Simple","symbol":{"type":"esriSFS"}}}""")]
    public async Task SaveOverride_WarnsWhenServerRenderingFallsBackToADefaultStyle(string drawingInfo)
    {
        var result = await SaveDrawingInfoAsync(drawingInfo);

        Assert.True(result.Succeeded);
        Assert.Contains("default style", result.Warning, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SaveOverride_ARendererTheServerDrawsSavesWithoutAWarning()
    {
        var result = await SaveDrawingInfoAsync("""{"renderer":{"type":"classBreaks","field":"area","classBreakInfos":[]}}""");

        Assert.True(result.Succeeded);
        Assert.Null(result.Warning);
    }

    private static Task<OperateLayerStyleOverrideSaveResult> SaveDrawingInfoAsync(string drawingInfo) =>
        new ServerOperateLayerStyleOverrideDataSource(
            new FakeLayersSource(1, ResourceId, "e2e_src_fs", "E2E Source"),
            CreateClient(_ => OkDocument(1, null)))
        .SaveOverrideAsync(new OperateLayerStyleOverrideEdit(ResourceId, LayerId: "1", PopupInfoJson: null, DrawingInfoJson: drawingInfo));

    [Fact]
    public async Task SaveOverride_BlankEdit_ClearsDocumentsWithNullBody()
    {
        var bodies = new Dictionary<string, string>(StringComparer.Ordinal);
        var source = new ServerOperateLayerStyleOverrideDataSource(
            new FakeLayersSource(1, ResourceId, "e2e_src_fs", "E2E Source"),
            CreateClient(request =>
            {
                bodies[request.RequestUri!.AbsolutePath] = request.Content?.ReadAsStringAsync().GetAwaiter().GetResult() ?? string.Empty;
                return OkDocument(1, null);
            }));

        var result = await source.SaveOverrideAsync(new OperateLayerStyleOverrideEdit(
            ResourceId, LayerId: "1", PopupInfoJson: "  ", DrawingInfoJson: string.Empty));

        Assert.True(result.Succeeded);
        Assert.Equal("null", bodies["/api/v1/admin/metadata/layers/1/popup-info"]);
        Assert.Equal("null", bodies["/api/v1/admin/metadata/layers/1/drawing-info"]);
    }

    [Fact]
    public async Task SaveOverride_InvalidJson_BlocksBeforeAnyNetworkCall()
    {
        var called = false;
        var source = new ServerOperateLayerStyleOverrideDataSource(
            new FakeLayersSource(1, ResourceId, "e2e_src_fs", "E2E Source"),
            CreateClient(_ =>
            {
                called = true;
                return OkDocument(1, null);
            }));

        var result = await source.SaveOverrideAsync(new OperateLayerStyleOverrideEdit(
            ResourceId, LayerId: "1", PopupInfoJson: "{ not json", DrawingInfoJson: string.Empty));

        Assert.False(called);
        Assert.False(result.Succeeded);
        Assert.NotNull(result.BindingState);
        Assert.Equal(OperateLayerStyleBindingState.Unsupported, result.BindingState!.State);
    }

    [Fact]
    public async Task GetOverrides_WhenLayerNotResolvable_ReturnsMissingBinding()
    {
        var source = new ServerOperateLayerStyleOverrideDataSource(
            new FakeLayersSource(1, "conn-1-layer-99", "e2e_src_fs", "Other"),
            CreateClient(_ => OkDocument(1, null)));

        var view = await source.GetOverridesAsync(ResourceId);

        Assert.Empty(view.Layers);
        Assert.Null(view.LayerId);
        Assert.Null(view.CanonicalResourceId);
        Assert.NotNull(view.BindingState);
        Assert.Equal(OperateLayerStyleBindingState.MissingBinding, view.BindingState!.State);
    }

    [Fact]
    public async Task GetOverrides_WhenServerForbids_SurfacesForbiddenBindingState()
    {
        var source = new ServerOperateLayerStyleOverrideDataSource(
            new FakeLayersSource(1, ResourceId, "e2e_src_fs", "E2E Source"),
            CreateClient(_ => new HttpResponseMessage(HttpStatusCode.Forbidden)));

        var view = await source.GetOverridesAsync(ResourceId);

        Assert.Empty(view.Layers);
        Assert.Equal(OperateLayerStyleBindingState.Forbidden, view.BindingState!.State);
    }

    [Fact]
    public async Task GetOverrides_WhenServerTimesOut_SurfacesTemporaryUnavailableStateWithoutClientErrorCode()
    {
        // HttpClient reports its own timeout as a TaskCanceledException that the caller did not request.
        var source = new ServerOperateLayerStyleOverrideDataSource(
            new FakeLayersSource(1, ResourceId, "e2e_src_fs", "E2E Source"),
            CreateClient(_ => throw new TaskCanceledException("net_http_request_timedout, 30")));

        var view = await source.GetOverridesAsync(ResourceId);

        Assert.Empty(view.Layers);
        Assert.Equal(OperateLayerStyleBindingState.Unavailable, view.BindingState!.State);
        Assert.StartsWith("honua-server did not answer in time", view.BindingState.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("net_http", view.BindingState.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetOverrides_WhenServerFails_KeepsTheServerDetailAndOffersRetry()
    {
        var source = new ServerOperateLayerStyleOverrideDataSource(
            new FakeLayersSource(1, ResourceId, "e2e_src_fs", "E2E Source"),
            CreateClient(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)));

        var view = await source.GetOverridesAsync(ResourceId);

        Assert.Equal(OperateLayerStyleBindingState.Unavailable, view.BindingState!.State);
        Assert.DoesNotContain("did not answer in time", view.BindingState.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetOverrides_WhenThrottled_SurfacesTemporaryUnavailableStateAndOffersRetry()
    {
        var source = new ServerOperateLayerStyleOverrideDataSource(
            new FakeLayersSource(1, ResourceId, "e2e_src_fs", "E2E Source"),
            CreateClient(_ =>
            {
                var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
                response.Headers.TryAddWithoutValidation("Retry-After", "30");
                return response;
            }));

        var view = await source.GetOverridesAsync(ResourceId);

        Assert.Equal(OperateLayerStyleBindingState.Unavailable, view.BindingState!.State);
        Assert.Contains("Wait 30 seconds", view.BindingState.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetOverrides_WhenLayerProjectionTimesOut_SurfacesTemporaryUnavailableStateInsteadOfMissingBinding()
    {
        var client = CreateClient(_ => throw new TaskCanceledException("net_http_request_timedout, 30"));
        var source = new ServerOperateLayerStyleOverrideDataSource(new HonuaServerOperateTransitionDataSource(client), client);

        var view = await source.GetOverridesAsync(ResourceId);

        Assert.Empty(view.Layers);
        Assert.Equal(OperateLayerStyleBindingState.Unavailable, view.BindingState!.State);
        Assert.Contains("layer projection", view.BindingState.Contract, StringComparison.Ordinal);
        Assert.StartsWith("honua-server did not answer in time", view.BindingState.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("No layer matching", view.BindingState.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetOverrides_WhenLayerProjectionIsForbidden_SurfacesForbiddenBindingState()
    {
        var client = CreateClient(_ => new HttpResponseMessage(HttpStatusCode.Forbidden));
        var source = new ServerOperateLayerStyleOverrideDataSource(new HonuaServerOperateTransitionDataSource(client), client);

        var view = await source.GetOverridesAsync(ResourceId);

        Assert.Equal(OperateLayerStyleBindingState.Forbidden, view.BindingState!.State);
    }

    [Fact]
    public async Task SaveOverride_WhenLayerProjectionTimesOut_BlocksAsUnavailableWithoutWriting()
    {
        var writes = 0;
        var client = CreateClient(request =>
        {
            if (request.Method == HttpMethod.Put)
            {
                writes++;
            }

            throw new TaskCanceledException("net_http_request_timedout, 30");
        });
        var source = new ServerOperateLayerStyleOverrideDataSource(new HonuaServerOperateTransitionDataSource(client), client);

        var result = await source.SaveOverrideAsync(new OperateLayerStyleOverrideEdit(ResourceId, LayerId: "1"));

        Assert.False(result.Succeeded);
        Assert.Equal(OperateLayerStyleBindingState.Unavailable, result.BindingState!.State);
        Assert.Equal(0, writes);
    }

    private static HttpResponseMessage JsonResponse(string content) =>
        new(HttpStatusCode.OK) { Content = new StringContent(content, System.Text.Encoding.UTF8, "application/json") };

    private static HttpResponseMessage OkDocument(int layerId, JsonElement? document) =>
        new(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new
            {
                success = true,
                data = new { layerId, document },
                timestamp = DateTimeOffset.UtcNow,
            }),
        };

    private static ServedLayerDrawingReader CreateFeatureServer(Func<HttpRequestMessage, HttpResponseMessage> responder) =>
        new(new HttpClient(new StubHandler(responder)), new Uri("https://honua.test/base"));

    private static IHonuaAdminOperateClient CreateClient(Func<HttpRequestMessage, HttpResponseMessage> responder)
    {
        var httpClient = new HttpClient(new StubHandler(responder)) { BaseAddress = BaseAddress };
        return new HonuaAdminOperateHttpClient(httpClient, new HonuaAdminOperateClientOptions(BaseAddress, "test-key"));
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            // Materialize content before returning so the request-body assertion can read it.
            _ = request.Content?.ReadAsStringAsync(cancellationToken).GetAwaiter().GetResult();
            return Task.FromResult(responder(request));
        }
    }

    // A presentation operation must resolve only the requested layer.
    private sealed class FakeLayersSource(int layerId, string resourceId, string serviceName, string layerName)
        : IOperateTransitionDataSource
    {
        public List<string> ScopedReads { get; } = [];

        public int? ServiceLayerIndex { get; init; }

        public string? FolderName { get; init; }

        public string? PublicName { get; init; }

        public Task<OperateServicesView> GetLayersViewAsync(CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("A presentation operation must not read the entire layer catalog.");

        public Task<OperateServicesView> GetLayerViewAsync(string requestedResourceId, CancellationToken cancellationToken = default)
        {
            ScopedReads.Add(requestedResourceId);
            var layer = new OperateServiceLayer(
                LayerId: layerId,
                Name: layerName,
                Geometry: "Polygon",
                CanonicalResourceId: resourceId,
                CanonicalResourceName: layerName)
            {
                ServiceLayerIndex = Honua.Console.Contracts.ServiceLayerIndex.From(ServiceLayerIndex)
            };
            var service = new OperateServiceDetail(
                Name: serviceName,
                DisplayName: serviceName,
                ServiceType: "FeatureServer",
                RuntimeStatus: "running",
                MetadataOwnership: "server",
                Layers: [layer],
                RuntimeSettings: [],
                Endpoints: [])
            {
                FolderName = FolderName,
                PublicName = PublicName
            };
            return Task.FromResult(new OperateServicesView([service], []));
        }

        public Task<OperateTransitionWorkspace> GetWorkspaceAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<OperateConnectionSummary?> FindConnectionAsync(string connectionId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<OperateResourceEditPreview?> FindResourceEditAsync(string resourceId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<OperateServiceDetail?> FindServiceAsync(string serviceName, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
