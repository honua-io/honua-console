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

    public required JsonObject Stored { get; init; }
    public string Renderer { get; init; } = SimpleRenderer("esriSFS");
    public string EntityTag { get; set; } = "\"style-v7\"";
    public bool MapLibreReadable { get; set; } = true;
    public JsonNode? LayerDrawing { get; set; }
    public bool LayerDrawingReadable { get; init; } = true;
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

    private async Task<HttpResponseMessage> RespondToAdminAsync(HttpRequestMessage request, string path)
    {
        if (path == LayerSettingsPath + "popup-info") return Json(LayerSetting(null));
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
