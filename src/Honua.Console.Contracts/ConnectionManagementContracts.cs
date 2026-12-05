using System.Text.Json;
using System.Text.Json.Serialization;

namespace Honua.Console.Contracts;

public sealed record HonuaAdminConnectionDetail
{
    public Guid ConnectionId { get; init; }

    public string? Name { get; init; }

    public string? Description { get; init; }

    public string? Host { get; init; }

    public int? Port { get; init; }

    public string? DatabaseName { get; init; }

    public string? Username { get; init; }

    public string? Provider { get; init; }

    public bool? SslRequired { get; init; }

    public string? SslMode { get; init; }

    public string? StorageType { get; init; }

    public string? CredentialReference { get; init; }

    public bool? IsActive { get; init; }

    public string? HealthStatus { get; init; }

    public DateTimeOffset? LastHealthCheck { get; init; }
}

public sealed record HonuaAdminUpdateConnectionRequest
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Description { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Host { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Port { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DatabaseName { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Username { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Password { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? SslRequired { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SslMode { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? IsActive { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SecretReference { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SecretType { get; init; }
}

public sealed record HonuaAdminDiscoverDatabasesRequest
{
    public string Provider { get; init; } = "postgis";

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Host { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Port { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Username { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Password { get; init; }

    public bool SslRequired { get; init; }

    public string SslMode { get; init; } = "Prefer";

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SecretReference { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SecretType { get; init; }
}

public sealed record HonuaAdminDiscoverDatabasesResponse
{
    public IReadOnlyList<string> Databases { get; init; } = [];

    public string? Provider { get; init; }
}

public partial interface IHonuaAdminOperateClient
{
    Task<HonuaAdminEndpointResult<HonuaAdminConnectionDetail>> GetConnectionDetailAsync(
        string connectionId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(HonuaAdminEndpointResult<HonuaAdminConnectionDetail>.FromIssue(
            new HonuaAdminEndpointIssue("Unsupported", "GET /api/v1/admin/connections/{id}", "This server does not expose connection details.")));

    Task<HonuaAdminEndpointResult<HonuaAdminConnectionSummary>> UpdateConnectionAsync(
        string connectionId,
        HonuaAdminUpdateConnectionRequest request,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(HonuaAdminEndpointResult<HonuaAdminConnectionSummary>.FromIssue(
            new HonuaAdminEndpointIssue("Unsupported", "PUT /api/v1/admin/connections/{id}", "This server does not support updating connections.")));

    Task<HonuaAdminEndpointResult<bool>> DeleteConnectionAsync(
        string connectionId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(HonuaAdminEndpointResult<bool>.FromIssue(
            new HonuaAdminEndpointIssue("Unsupported", "DELETE /api/v1/admin/connections/{id}", "This server does not support deleting connections.")));

    Task<HonuaAdminEndpointResult<HonuaAdminDiscoverDatabasesResponse>> DiscoverDatabasesAsync(
        HonuaAdminDiscoverDatabasesRequest request,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(HonuaAdminEndpointResult<HonuaAdminDiscoverDatabasesResponse>.FromIssue(
            new HonuaAdminEndpointIssue("Unsupported", "POST /api/v1/admin/connections/discover-databases", "This server does not support database discovery.")));
}

public sealed partial class HonuaAdminOperateHttpClient
{
    public Task<HonuaAdminEndpointResult<HonuaAdminConnectionDetail>> GetConnectionDetailAsync(
        string connectionId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionId);

        return GetEnvelopeAsync<HonuaAdminConnectionDetail>(
            $"/api/v1/admin/connections/{Uri.EscapeDataString(connectionId)}",
            "GET /api/v1/admin/connections/{id}",
            cancellationToken);
    }

    public Task<HonuaAdminEndpointResult<HonuaAdminConnectionSummary>> UpdateConnectionAsync(
        string connectionId,
        HonuaAdminUpdateConnectionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionId);
        ArgumentNullException.ThrowIfNull(request);

        return SendEnvelopeAsync<HonuaAdminConnectionSummary>(
            () => JsonRequest(HttpMethod.Put, $"/api/v1/admin/connections/{Uri.EscapeDataString(connectionId)}", request),
            "PUT /api/v1/admin/connections/{id}",
            cancellationToken);
    }

    public Task<HonuaAdminEndpointResult<bool>> DeleteConnectionAsync(
        string connectionId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionId);

        var call = new AdminEndpointCall<bool>(
            () => Request(HttpMethod.Delete, $"/api/v1/admin/connections/{Uri.EscapeDataString(connectionId)}"),
            "DELETE /api/v1/admin/connections/{id}",
            new(
                AdminFailureMappings.ServerMessageAndFieldErrors,
                AdminResponseBodies.Optional<HonuaAdminApiResponse<JsonElement?>, bool>(WriteEnvelope, _ => true)));
        return _transport.SendAsync(call, cancellationToken);
    }

    public Task<HonuaAdminEndpointResult<HonuaAdminDiscoverDatabasesResponse>> DiscoverDatabasesAsync(
        HonuaAdminDiscoverDatabasesRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return SendEnvelopeAsync<HonuaAdminDiscoverDatabasesResponse>(
            () => JsonRequest(HttpMethod.Post, "/api/v1/admin/connections/discover-databases", request),
            "POST /api/v1/admin/connections/discover-databases",
            cancellationToken);
    }
}
