using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using Honua.Console.Contracts;
using Honua.Console.Shell.Services;

namespace Honua.Console.IntegrationTests;

internal sealed class SingleOperatorValidator : IConsoleAuthorityBindingValidator
{
    public const string Binding = "operator-binding";

    public Task<bool> IsCurrentAsync(string binding, CancellationToken cancellationToken = default) => Task.FromResult(binding == Binding);

    public Task<string?> CaptureAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(Binding);
}

internal sealed class SharedStyleServer : HttpMessageHandler
{
    public const string LayerResourceId = $"res-layer-{ConnectionId}-3";
    public const string ConsoleLayerId = $"{ConnectionId}-layer-3";
    private const string ConnectionId = "5b1f7c0e-3f0a-4c53-9a55-0d9f3f3f7a10";
    private const string LayerSettingsPath = "/api/v1/admin/metadata/layers/3/";

    public required JsonObject Stored { get; set; }

    // The style as the server holds it, when that differs from the one it sends to a map.
    public JsonObject? StoredAsWritten { get; init; }
    public int LayerStyleVersion { get; init; } = 7;
    public bool StoredAsWrittenReadable { get; set; } = true;
    public string? RefusalDetail { get; set; }
    public string Renderer { get; set; } = SimpleRenderer("esriSFS");
    public string EntityTag { get; set; } = "\"style-v7\"";
    public bool MapLibreReadable { get; set; } = true;
    public JsonNode? LayerDrawing { get; set; }
    public bool LayerDrawingReadable { get; init; } = true;
    public bool StoresRenderers { get; set; }
    public List<string> Writes { get; } = [];
    public List<string> LayerDrawingReads { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        request.Options.Set(ConsoleAuthorityRequestOptions.Resolved, SingleOperatorValidator.Binding);
        var path = request.RequestUri!.AbsolutePath;
        if (path.StartsWith("/api/v1/admin/", StringComparison.Ordinal)) return await RespondToAdminAsync(request, path);
        if (request.Method == HttpMethod.Put)
        {
            Writes.Add(await request.Content!.ReadAsStringAsync(cancellationToken));
            if (RefusalDetail is { } detail)
            {
                return new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent($$"""{"detail":"{{detail}}"}""", Encoding.UTF8, "application/problem+json") };
            }

            if (StoresRenderers) Store(JsonNode.Parse(Writes[^1])!.AsObject());
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }

        if (path.EndsWith("/impact", StringComparison.Ordinal)) return Json(Impact(path.Split('/')[^2]));
        if (request.Headers.Accept.ToString().Contains("esri", StringComparison.OrdinalIgnoreCase)) return Json(Renderer);
        return MapLibreReadable ? Json(Stored.ToJsonString()) : new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
    }

    // Sizes in points, as the server gives them for the plain styles of these tests.
    public static string SimpleRenderer(string symbolType) => new JsonObject
    {
        ["renderer"] = new JsonObject
        {
            ["type"] = "simple",
            ["symbol"] = new JsonObject
            {
                ["type"] = symbolType,
                ["color"] = new JsonArray(1, 2, 3, 255),
                ["size"] = 6,
                ["width"] = 1.5,
                ["outline"] = new JsonObject { ["type"] = "esriSLS", ["width"] = symbolType == "esriSFS" ? 0.5625 : 0.75 }
            }
        }
    }.ToJsonString();

    public static SharedStyleServer Storing(JsonObject drawingInfo)
    {
        var server = new SharedStyleServer { Stored = [], StoresRenderers = true };
        server.Store(drawingInfo);
        return server;
    }

    // Converts the colors and sizes of a plain, visible renderer to a map style and back as the server does: sizes in
    // pixels, and every line 1.5 pt.
    private void Store(JsonObject drawingInfo)
    {
        var symbol = drawingInfo["renderer"]!["symbol"]!.DeepClone().AsObject();
        var outline = symbol["outline"] as JsonObject;
        var layers = (string?)symbol["type"] switch
        {
            "esriSLS" => new JsonArray(DrawnLayer("line", "line", new() { ["line-color"] = Rgba(symbol), ["line-width"] = Pixels(symbol["width"]) })),
            "esriSMS" => new JsonArray(DrawnLayer("circle", "circle", new() { ["circle-color"] = Rgba(symbol), ["circle-radius"] = Pixels(symbol["size"]) / 2, ["circle-stroke-color"] = Rgba(outline!), ["circle-stroke-width"] = Pixels(outline!["width"]) })),
            _ => new JsonArray(
                DrawnLayer("fill", "fill", new() { ["fill-color"] = Rgba(symbol) }),
                DrawnLayer("outline", "line", new() { ["line-color"] = Rgba(outline!), ["line-width"] = Pixels(outline!["width"]) }))
        };
        Stored = new JsonObject
        {
            ["version"] = 8,
            ["name"] = "shared",
            ["sources"] = new JsonObject { ["layer-3"] = new JsonObject { ["type"] = "vector", ["tiles"] = new JsonArray("/tiles/3/{z}/{x}/{y}.mvt"), ["minzoom"] = 0, ["maxzoom"] = 22 } },
            ["layers"] = layers
        };
        if ((string?)symbol["type"] == "esriSLS") symbol["width"] = 1.5;
        Renderer = new JsonObject { ["renderer"] = new JsonObject { ["type"] = "simple", ["symbol"] = symbol } }.ToJsonString();
        EntityTag = $"\"style-v{8 + Writes.Count}\"";
    }

    private static JsonObject DrawnLayer(string idSuffix, string type, JsonObject paint) => new()
    {
        ["id"] = $"layer-3-{idSuffix}",
        ["type"] = type,
        ["source"] = "layer-3",
        ["source-layer"] = "layer",
        ["paint"] = paint
    };

    private static string Rgba(JsonObject symbol)
    {
        var color = symbol["color"]!.AsArray().Select(channel => (int)channel!).ToArray();
        return string.Create(CultureInfo.InvariantCulture, $"rgba({color[0]},{color[1]},{color[2]},{color[3] / 255d:0.###})");
    }

    private static double Pixels(JsonNode? points) => double.Parse(points!.ToString(), CultureInfo.InvariantCulture) * 96 / 72;

    private async Task<HttpResponseMessage> RespondToAdminAsync(HttpRequestMessage request, string path)
    {
        if (path == LayerSettingsPath + "popup-info") return Json(LayerSetting(null));
        if (path == LayerSettingsPath + "style")
        {
            return StoredAsWrittenReadable
                ? Json(new JsonObject { ["success"] = true, ["data"] = new JsonObject { ["styleVersion"] = LayerStyleVersion, ["mapLibreStyle"] = (StoredAsWritten ?? Stored).DeepClone() } }.ToJsonString())
                : new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        }

        if (path != LayerSettingsPath + "drawing-info") return new HttpResponseMessage(HttpStatusCode.NotFound);
        if (!LayerDrawingReadable) return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        if (request.Method == HttpMethod.Put)
        {
            LayerDrawing = JsonNode.Parse(await request.Content!.ReadAsStringAsync());
        }
        else
        {
            LayerDrawingReads.Add(path);
        }

        return Json(LayerSetting(LayerDrawing));
    }

    private static string LayerSetting(JsonNode? document) => new JsonObject
    {
        ["success"] = true,
        ["data"] = new JsonObject { ["layerId"] = 3, ["document"] = document?.DeepClone() }
    }.ToJsonString();

    private HttpResponseMessage Json(string content)
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(content, Encoding.UTF8, "application/json") };
        response.Headers.ETag = EntityTagHeaderValue.Parse(EntityTag);
        return response;
    }

    private string Impact(string styleId) => new JsonObject
    {
        ["styleId"] = styleId,
        ["styleVersion"] = 7,
        ["etag"] = EntityTag,
        ["contentHash"] = new string('a', 64),
        ["impactHash"] = new string('b', 64),
        ["associations"] = new JsonArray(new JsonObject { ["resourceId"] = LayerResourceId, ["name"] = "Parcels", ["title"] = "County parcels" }),
        ["consumers"] = new JsonArray(),
        ["canEdit"] = true,
        ["impactComplete"] = true
    }.ToJsonString();
}
