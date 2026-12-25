using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

public sealed record ServedLayerDrawing(JsonElement? DrawingInfo)
{
    private static readonly int[] ServerDefaultColor = [45, 105, 165];

    // True for a default renderer, and for a drawing that differs from the layer's style in its labels only.
    public bool MayStandInFor(ServedLayerDrawing? styleDrawing)
    {
        if (DrawingInfo is not { } drawing || HasServerDefaultRenderer(drawing))
        {
            return true;
        }

        var served = JsonObject.Create(drawing)!;
        var styled = styleDrawing?.DrawingInfo is { ValueKind: JsonValueKind.Object } style ? JsonObject.Create(style)! : [];
        served.Remove("labelingInfo");
        styled.Remove("labelingInfo");
        return JsonNode.DeepEquals(served, styled);
    }

    private static bool HasServerDefaultRenderer(JsonElement drawing) =>
        JsonNode.Parse(drawing.GetRawText())!["renderer"] is JsonObject renderer
        && LayerStyleDrawingCodec.MatchesType(renderer, "simple")
        && renderer["symbol"] is JsonObject symbol
        && symbol["color"] is JsonArray color
        && color.Take(3).Select(channel => channel?.ToString()).SequenceEqual(ServerDefaultColor.Select(channel => channel.ToString(CultureInfo.InvariantCulture)));
}

// Reads only the drawingInfo member of a FeatureServer layer, the renderer the server serves for it
// (a stored document, a saved style or its default), so the Style page can start from it.
public sealed class ServedLayerDrawingReader
{
    private readonly HttpClient _http;
    private readonly Uri _serverRoot;

    public ServedLayerDrawingReader(HttpClient http, Uri serverBaseUri)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        ArgumentNullException.ThrowIfNull(serverBaseUri);
        // Slash-terminated so a base path such as https://host/honua survives relative resolution.
        _serverRoot = serverBaseUri.AbsoluteUri.EndsWith('/') ? serverBaseUri : new Uri(serverBaseUri.AbsoluteUri + "/");
    }

    // Null when the read fails. A layer that serves no drawingInfo gives an answer without one.
    public async Task<ServedLayerDrawing?> ReadAsync(string publicServicePath, ServiceLayerIndex layerIndex, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(publicServicePath);
        var servicePath = string.Join('/', publicServicePath.Split('/').Select(Uri.EscapeDataString));
        var layerUri = new Uri(_serverRoot, $"rest/services/{servicePath}/FeatureServer/{layerIndex}?f=json");
        try
        {
            using var response = await _http.GetAsync(layerUri, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            await using var body = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var layer = await JsonDocument.ParseAsync(body, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (layer.RootElement.ValueKind != JsonValueKind.Object || layer.RootElement.TryGetProperty("error", out _)) return null;
            return new(layer.RootElement.TryGetProperty("drawingInfo", out var drawingInfo) && drawingInfo.ValueKind == JsonValueKind.Object
                ? drawingInfo.Clone()
                : null);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException
            || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return null;
        }
    }
}
