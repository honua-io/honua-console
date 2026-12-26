namespace Honua.Console.Contracts;

public sealed record HonuaAdminLayerProtocolsResponse
{
    public string? ServiceName { get; init; }

    public int ServiceLayerIndex { get; init; }

    public IReadOnlyList<string> ServiceProtocols { get; init; } = [];

    public IReadOnlyList<string> DisabledProtocols { get; init; } = [];

    public IReadOnlyList<string> EffectiveProtocols { get; init; } = [];
}

public sealed record HonuaAdminUpdateLayerProtocolsRequest
{
    public required IReadOnlyList<string> DisabledProtocols { get; init; }
}

public interface IHonuaLayerProtocolsClient
{
    Task<HonuaAdminEndpointResult<HonuaAdminLayerProtocolsResponse>> GetLayerProtocolsAsync(
        string serviceName,
        ServiceLayerIndex serviceLayerIndex,
        CancellationToken cancellationToken = default);

    Task<HonuaAdminEndpointResult<HonuaAdminLayerProtocolsResponse>> UpdateLayerProtocolsAsync(
        string serviceName,
        ServiceLayerIndex serviceLayerIndex,
        HonuaAdminUpdateLayerProtocolsRequest request,
        CancellationToken cancellationToken = default);
}

public sealed partial class HonuaAdminOperateHttpClient : IHonuaLayerProtocolsClient
{
    public Task<HonuaAdminEndpointResult<HonuaAdminLayerProtocolsResponse>> GetLayerProtocolsAsync(
        string serviceName,
        ServiceLayerIndex serviceLayerIndex,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceName);
        var path = LayerProtocolsPath(serviceName, serviceLayerIndex);
        return GetEnvelopeAsync<HonuaAdminLayerProtocolsResponse>(
            path,
            "GET /api/v1/admin/services/{serviceName}/layers/{serviceLayerIndex}/protocols",
            cancellationToken);
    }

    public Task<HonuaAdminEndpointResult<HonuaAdminLayerProtocolsResponse>> UpdateLayerProtocolsAsync(
        string serviceName,
        ServiceLayerIndex serviceLayerIndex,
        HonuaAdminUpdateLayerProtocolsRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceName);
        ArgumentNullException.ThrowIfNull(request);
        var path = LayerProtocolsPath(serviceName, serviceLayerIndex);
        return SendEnvelopeAsync<HonuaAdminLayerProtocolsResponse>(
            () => JsonRequest(HttpMethod.Put, path, request),
            "PUT /api/v1/admin/services/{serviceName}/layers/{serviceLayerIndex}/protocols",
            cancellationToken);
    }

    private static string LayerProtocolsPath(string serviceName, ServiceLayerIndex serviceLayerIndex) =>
        $"/api/v1/admin/services/{Uri.EscapeDataString(serviceName)}/layers/{serviceLayerIndex}/protocols";
}
