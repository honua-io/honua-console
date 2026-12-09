using System.Text.Json;
using Honua.Console.Contracts;

namespace Honua.Console.Shell.Services;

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

    // Null when the layer serves no drawingInfo or the read fails: losing the seed must not block styling.
    public async Task<JsonElement?> ReadAsync(string publicServicePath, ServiceLayerIndex layerIndex, CancellationToken cancellationToken = default)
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
            return layer.RootElement.ValueKind == JsonValueKind.Object
                && layer.RootElement.TryGetProperty("drawingInfo", out var drawingInfo)
                && drawingInfo.ValueKind == JsonValueKind.Object
                    ? drawingInfo.Clone()
                    : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException
            || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return null;
        }
    }
}
