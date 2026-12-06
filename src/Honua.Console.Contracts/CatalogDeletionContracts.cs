using System.Globalization;
using System.Net;
using System.Text.Json;

namespace Honua.Console.Contracts;

// SHIM(honua-sdk-dotnet#166): Honua.Sdk.Admin 6.4.0 has no layer or service deletion projection.
public sealed record HonuaAdminCatalogDeletion
{
    public IReadOnlyList<int> DeletedStorageLayerIds { get; init; } = [];

    public IReadOnlyList<int> UnlinkedStorageLayerIds { get; init; } = [];

    public string? DeletedServiceName { get; init; }
}

// SHIM(honua-sdk-dotnet#166): mirrors the server LayerReference named in a deletion 409.
// A map, app or other Studio item, or a relationship, that still uses what was going to be deleted.
public sealed record HonuaAdminCatalogReference
{
    public string Kind { get; init; } = string.Empty;

    public string Id { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;
}

// SHIM(honua-sdk-dotnet#166): Console outcome over the server deletion result and its 409 conflict.
// Either the delete happened, or the server kept everything because the references still use it.
public sealed record HonuaAdminCatalogDeletionOutcome
{
    public HonuaAdminCatalogDeletion? Deleted { get; init; }

    public IReadOnlyList<HonuaAdminCatalogReference> References { get; init; } = [];

    public string? Message { get; init; }
}

internal static class CatalogDeletionRoutes
{
    public const string DeleteLayer = "DELETE /api/v1/admin/connections/{id}/layers/{storageLayerId}";

    public const string DeleteService = "DELETE /api/v1/admin/connections/{id}/services/{serviceName}";
}

public partial interface IHonuaAdminOperateClient
{
    Task<HonuaAdminEndpointResult<HonuaAdminCatalogDeletionOutcome>> DeleteLayerAsync(
        string connectionId,
        int storageLayerId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(HonuaAdminEndpointResult<HonuaAdminCatalogDeletionOutcome>.FromIssue(
            new HonuaAdminEndpointIssue("Unsupported", CatalogDeletionRoutes.DeleteLayer, "This server does not support deleting layers.")));

    Task<HonuaAdminEndpointResult<HonuaAdminCatalogDeletionOutcome>> DeleteServiceAsync(
        string connectionId,
        string serviceName,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(HonuaAdminEndpointResult<HonuaAdminCatalogDeletionOutcome>.FromIssue(
            new HonuaAdminEndpointIssue("Unsupported", CatalogDeletionRoutes.DeleteService, "This server does not support deleting services.")));
}

public sealed partial class HonuaAdminOperateHttpClient
{
    private sealed record CatalogDeletionConflict
    {
        public IReadOnlyList<HonuaAdminCatalogReference> References { get; init; } = [];
    }

    public Task<HonuaAdminEndpointResult<HonuaAdminCatalogDeletionOutcome>> DeleteLayerAsync(
        string connectionId,
        int storageLayerId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionId);

        return DeleteCatalogEntryAsync(
            $"/api/v1/admin/connections/{Uri.EscapeDataString(connectionId)}/layers/{storageLayerId.ToString(CultureInfo.InvariantCulture)}",
            CatalogDeletionRoutes.DeleteLayer,
            cancellationToken);
    }

    public Task<HonuaAdminEndpointResult<HonuaAdminCatalogDeletionOutcome>> DeleteServiceAsync(
        string connectionId,
        string serviceName,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionId);
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceName);

        return DeleteCatalogEntryAsync(
            $"/api/v1/admin/connections/{Uri.EscapeDataString(connectionId)}/services/{Uri.EscapeDataString(serviceName)}",
            CatalogDeletionRoutes.DeleteService,
            cancellationToken);
    }

    private Task<HonuaAdminEndpointResult<HonuaAdminCatalogDeletionOutcome>> DeleteCatalogEntryAsync(
        string path,
        string contract,
        CancellationToken cancellationToken)
    {
        var call = new AdminEndpointCall<HonuaAdminCatalogDeletionOutcome>(
            () => Request(HttpMethod.Delete, path),
            contract,
            new AdminResponseHandling<HonuaAdminCatalogDeletionOutcome>(
                CatalogDeletionRefusal(),
                async (callContract, response, token) =>
                {
                    var deleted = await AdminResponseBodies.Envelope<HonuaAdminCatalogDeletion>(WriteEnvelope, MissingData)(
                        callContract, response, token).ConfigureAwait(false);
                    return deleted.Data is { } data
                        ? HonuaAdminEndpointResult<HonuaAdminCatalogDeletionOutcome>.FromData(new() { Deleted = data })
                        : HonuaAdminEndpointResult<HonuaAdminCatalogDeletionOutcome>.FromIssue(deleted.Issue!);
                }));
        return _transport.SendAsync(call, cancellationToken);
    }

    // A 409 that names references is an answer, not a failure: the server kept the layer and says why.
    private static AdminResponseReader<HonuaAdminCatalogDeletionOutcome> CatalogDeletionRefusal() =>
        async (contract, response, cancellationToken) =>
        {
            var payload = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.Conflict && ReadConflictReferences(payload) is { Count: > 0 } references)
            {
                return HonuaAdminEndpointResult<HonuaAdminCatalogDeletionOutcome>.FromData(new()
                {
                    References = references,
                    Message = AdminFailureMappings.ParseServerMessage(payload)
                });
            }

            var issue = AdminEndpointIssueFactory.CreateIssue(contract, response, payload);
            return HonuaAdminEndpointResult<HonuaAdminCatalogDeletionOutcome>.FromIssue(
                AdminFailureMappings.ParseServerMessage(payload) is { Length: > 0 } message ? issue with { Detail = message } : issue);
        };

    private static IReadOnlyList<HonuaAdminCatalogReference>? ReadConflictReferences(string payload)
    {
        try
        {
            var envelope = JsonSerializer.Deserialize<HonuaAdminApiResponse<CatalogDeletionConflict>>(payload, JsonOptions);
            return envelope?.Data?.References;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
