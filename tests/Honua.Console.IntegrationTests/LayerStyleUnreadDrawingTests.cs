using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Components.Operate;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed class LayerStyleUnreadDrawingTests
{
    private const string LayerPath = "/api/v1/admin/metadata/layers/3/";
    private const string RendererControls = "[data-style-renderer-builder], [data-style-labels-builder]";

    [Fact]
    public void ALayerWhoseDrawingCannotBeReadOffersNoDrawingControls()
    {
        var server = new LayerServer { DrawingReadable = false };
        using var context = Context(server);
        var panel = Open(context);

        Assert.Empty(panel.FindAll(RendererControls));
        Assert.Contains("could not read how this layer is drawn", panel.Find("[data-style-drawing-unread]").TextContent, StringComparison.Ordinal);

        panel.Find("[data-style-popup-title]").Change("Parcel");
        panel.Find("[data-layer-style-save]").Click();

        panel.WaitForAssertion(() => Assert.Equal(["popup-info"], server.Writes));
    }

    [Fact]
    public void ReadingTheDrawingAgainKeepsThePopupEdit()
    {
        var server = new LayerServer { DrawingReadable = false };
        using var context = Context(server);
        var panel = Open(context);
        panel.Find("[data-style-popup-title]").Change("Parcel");

        server.DrawingReadable = true;
        panel.Find("[data-style-drawing-retry]").Click();

        panel.WaitForAssertion(() => Assert.Equal("#0a141e", panel.Find("[data-style-fill-color]").GetAttribute("value")));
        Assert.Equal("Parcel", panel.Find("[data-style-popup-title]").GetAttribute("value"));
        Assert.Empty(panel.FindAll("[data-style-drawing-unread]"));
    }

    [Fact]
    public void AnotherLayerCanBeReadAgainWhileTheFirstOneIsStillRead()
    {
        using var context = Context(new LayerServer());
        context.Services.AddSingleton<IOperateLayerStyleOverrideDataSource>(new UnansweredRetries());
        var panel = Open(context);
        panel.Find("[data-style-drawing-retry]").Click();
        Assert.True(panel.Find("[data-style-drawing-retry]").HasAttribute("disabled"));

        panel.Render(parameters => parameters.Add(component => component.ResourceId, "other"));

        panel.WaitForAssertion(() => Assert.False(panel.Find("[data-style-drawing-retry]").HasAttribute("disabled")));
    }

    [Fact]
    public void APopupThatWasSavedIsNotSentAgainWhenTheDrawingFails()
    {
        var server = new LayerServer { DrawingWritable = false };
        using var context = Context(server);
        var panel = Open(context);
        panel.Find("[data-style-popup-title]").Change("Parcel");
        panel.Find("[data-style-transparency]").Change("40");

        panel.Find("[data-layer-style-save]").Click();
        panel.WaitForAssertion(() => Assert.Contains("The popup was saved.", panel.Find("[data-layer-style-popup-saved]").TextContent, StringComparison.Ordinal));
        server.DrawingWritable = true;
        panel.Find("[data-layer-style-save]").Click();

        panel.WaitForAssertion(() => Assert.Single(panel.FindAll("[data-layer-style-saved]")));
        Assert.Equal(["popup-info", "drawing-info", "drawing-info"], server.Writes);
    }

    [Fact]
    public void ClearingAStoredDrawingShowsHowTheLayerIsDrawnWithoutIt()
    {
        var server = new LayerServer { StoredDrawing = JsonNode.Parse("""{"renderer":{"type":"simple","symbol":{"type":"esriSFS","color":[255,0,0,255]}}}""") };
        using var context = Context(server);
        var panel = Open(context);

        panel.Find("[data-layer-style-drawing]").Change(string.Empty);
        panel.Find("[data-layer-style-save]").Click();

        panel.WaitForAssertion(() => Assert.Equal("#0a141e", panel.Find("[data-style-fill-color]").GetAttribute("value")));
    }

    private static BunitContext Context(LayerServer server)
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddSingleton<IConsoleNotificationService, ConsoleNotificationService>();
        context.Services.AddSingleton<IStudioMapStyleCatalogDataSource>(new HonuaServerStudioMapStyleCatalogDataSource(
            new HonuaOgcStylesHttpClient(new HttpClient(server), new HonuaOgcStylesClientOptions(new Uri("https://server.example"), AuthorityBindingSupported: true)),
            new SingleOperatorValidator()));
        context.Services.AddSingleton<IOperateLayerStyleOverrideDataSource>(new ServerOperateLayerStyleOverrideDataSource(
            new DatasetDataSource(layers: [new(3, "Parcels", "Polygon", SharedStyleServer.ConsoleLayerId, "Parcels")]),
            new HonuaAdminOperateHttpClient(new HttpClient(server), new HonuaAdminOperateClientOptions(new Uri("https://server.example"), "test-key"))));
        return context;
    }

    private static IRenderedComponent<LayerStyleBuilderPanel> Open(BunitContext context)
    {
        var panel = context.Render<LayerStyleBuilderPanel>(parameters => parameters.Add(component => component.ResourceId, SharedStyleServer.ConsoleLayerId));
        panel.WaitForElement("[data-layer-style-save]");
        return panel;
    }

    private sealed class UnansweredRetries : IOperateLayerStyleOverrideDataSource
    {
        private readonly HashSet<string> _read = [];

        public Task<OperateLayerStyleOverrideView> GetOverridesAsync(string resourceId, CancellationToken cancellationToken = default) => _read.Add(resourceId)
            ? Task.FromResult(new OperateLayerStyleOverrideView(resourceId, [new("3", "maui", resourceId) { DrawingUnread = true }]))
            : new TaskCompletionSource<OperateLayerStyleOverrideView>().Task;

        public Task<OperateLayerStyleOverrideSaveResult> SaveOverrideAsync(OperateLayerStyleOverrideEdit edit, CancellationToken cancellationToken = default) =>
            Task.FromResult(new OperateLayerStyleOverrideSaveResult(true));
    }

    private sealed class LayerServer : HttpMessageHandler
    {
        public bool DrawingReadable { get; set; } = true;

        public bool DrawingWritable { get; set; } = true;

        public JsonNode? StoredDrawing { get; set; }

        public List<string> Writes { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Options.Set(ConsoleAuthorityRequestOptions.Resolved, SingleOperatorValidator.Binding);
            var path = request.RequestUri!.AbsolutePath;
            if (request.Method == HttpMethod.Put)
            {
                Writes.Add(path[LayerPath.Length..]);
                var document = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
                if (path.EndsWith("/drawing-info", StringComparison.Ordinal))
                {
                    if (!DrawingWritable) return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
                    StoredDrawing = document;
                }

                return Document(document);
            }

            return path switch
            {
                LayerPath + "popup-info" => Document(null),
                LayerPath + "drawing-info" => Document(StoredDrawing),
                LayerPath + "style" when DrawingReadable => Json("""
                    {"success":true,"data":{"drawingInfo":{"renderer":{"type":"simple","symbol":{"type":"esriSFS","color":[10,20,30,255]}}}}}
                    """),
                _ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            };
        }

        private static HttpResponseMessage Document(JsonNode? document) => Json(new JsonObject
        {
            ["success"] = true,
            ["data"] = new JsonObject { ["layerId"] = 3, ["document"] = document?.DeepClone() }
        }.ToJsonString());

        private static HttpResponseMessage Json(string content) =>
            new(HttpStatusCode.OK) { Content = new StringContent(content, Encoding.UTF8, "application/json") };
    }
}
