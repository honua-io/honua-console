using System.Text.Json;

namespace Honua.Console.Contracts;

// The style of a layer exactly as the server holds it.
public sealed record HonuaAdminLayerStyle
{
    public JsonElement? MapLibreStyle { get; init; }

    public JsonElement? DrawingInfo { get; init; }

    // Zero while nobody has stored a style for the layer.
    public int? StyleVersion { get; init; }
}

public sealed partial class HonuaAdminOperateHttpClient
{
    public Task<HonuaAdminEndpointResult<HonuaAdminLayerStyle>> GetLayerStyleAsync(
        int layerId,
        CancellationToken cancellationToken = default) =>
        GetEnvelopeAsync<HonuaAdminLayerStyle>(
            $"/api/v1/admin/metadata/layers/{layerId}/style",
            "GET /api/v1/admin/metadata/layers/{layerId}/style",
            cancellationToken);
}
