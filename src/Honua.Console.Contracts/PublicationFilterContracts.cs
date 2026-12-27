namespace Honua.Console.Contracts;

public sealed record HonuaAdminPublicationFilterResponse
{
    public string LayerId { get; init; } = string.Empty;

    public string ResourceId { get; init; } = string.Empty;

    public string ServiceId { get; init; } = string.Empty;

    public HonuaAdminPermanentFilter? PermanentFilter { get; init; }
}

public interface IHonuaPublicationFilterClient
{
    Task<HonuaAdminEndpointResult<HonuaAdminPublicationFilterResponse>> GetPublicationFilterAsync(
        string layerId,
        CancellationToken cancellationToken = default);

    Task<HonuaAdminEndpointResult<HonuaAdminPublicationFilterResponse>> UpdatePublicationFilterAsync(
        string layerId,
        HonuaAdminLayerFilterUpdate request,
        CancellationToken cancellationToken = default);
}

public sealed partial class HonuaAdminOperateHttpClient : IHonuaPublicationFilterClient
{
    public Task<HonuaAdminEndpointResult<HonuaAdminPublicationFilterResponse>> GetPublicationFilterAsync(
        string layerId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(layerId);
        var path = PublicationFilterPath(layerId);
        return GetEnvelopeAsync<HonuaAdminPublicationFilterResponse>(
            path,
            "GET /api/v1/admin/metadata/published-layers/{layerId}/filter",
            cancellationToken);
    }

    public Task<HonuaAdminEndpointResult<HonuaAdminPublicationFilterResponse>> UpdatePublicationFilterAsync(
        string layerId,
        HonuaAdminLayerFilterUpdate request,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(layerId);
        ArgumentNullException.ThrowIfNull(request);
        var path = PublicationFilterPath(layerId);
        return SendEnvelopeAsync<HonuaAdminPublicationFilterResponse>(
            () => JsonRequest(HttpMethod.Put, path, request),
            "PUT /api/v1/admin/metadata/published-layers/{layerId}/filter",
            cancellationToken);
    }

    private static string PublicationFilterPath(string layerId) =>
        $"/api/v1/admin/metadata/published-layers/{Uri.EscapeDataString(layerId)}/filter";
}
