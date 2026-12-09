using System.Globalization;
using System.Net;
using System.Text.Json;

namespace Honua.Console.Contracts;

// SDK shim: Honua.Sdk.Admin 6.4.0 has no layer or service deletion projection (see SDK_SHIM_POLICY.md).
public sealed record HonuaAdminCatalogDeletion
{
    public IReadOnlyList<int> DeletedStorageLayerIds { get; init; } = [];

    public IReadOnlyList<int> UnlinkedStorageLayerIds { get; init; } = [];

    public string? DeletedServiceName { get; init; }
}

// A table an import created in a connection and that no Layer has published yet.
public sealed record HonuaAdminImportedTable(string ConnectionId, string Schema, string Table);

// A map, app or other Studio item, or a relationship, that still uses what was going to be deleted.
public sealed record HonuaAdminCatalogReference
{
    public string Kind { get; init; } = string.Empty;

    public string Id { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;
}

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

    public const string DeleteImportedTable = "DELETE /api/v1/admin/connections/{id}/tables/{schema}/{table}";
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

    Task<HonuaAdminEndpointResult<HonuaAdminCatalogDeletionOutcome>> DeleteImportedTableAsync(
        HonuaAdminImportedTable table,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(HonuaAdminEndpointResult<HonuaAdminCatalogDeletionOutcome>.FromIssue(
            new HonuaAdminEndpointIssue("Unsupported", CatalogDeletionRoutes.DeleteImportedTable, "This server does not support deleting imported tables.")));
}

public sealed partial class HonuaAdminOperateHttpClient
{
    private const string LayerReferenceKind = "layer";

    private sealed record CatalogDeletionConflict
    {
        public IReadOnlyList<HonuaAdminCatalogReference> References { get; init; } = [];
    }

    private sealed record ImportedTableReference(int StorageLayerId, string LayerName);

    private sealed record ImportedTableConflict
    {
        public IReadOnlyList<ImportedTableReference> References { get; init; } = [];
    }

    private sealed record CatalogDeletionRequest(
        string Path,
        string Contract,
        Func<string, IReadOnlyList<HonuaAdminCatalogReference>?> ReadReferences);

    public Task<HonuaAdminEndpointResult<HonuaAdminCatalogDeletionOutcome>> DeleteLayerAsync(
        string connectionId,
        int storageLayerId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionId);

        return DeleteCatalogEntryAsync(
            new(
                $"/api/v1/admin/connections/{Uri.EscapeDataString(connectionId)}/layers/{storageLayerId.ToString(CultureInfo.InvariantCulture)}",
                CatalogDeletionRoutes.DeleteLayer,
                ReadConflictReferences),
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
            new(
                $"/api/v1/admin/connections/{Uri.EscapeDataString(connectionId)}/services/{Uri.EscapeDataString(serviceName)}",
                CatalogDeletionRoutes.DeleteService,
                ReadConflictReferences),
            cancellationToken);
    }

    public Task<HonuaAdminEndpointResult<HonuaAdminCatalogDeletionOutcome>> DeleteImportedTableAsync(
        HonuaAdminImportedTable table,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentException.ThrowIfNullOrWhiteSpace(table.ConnectionId);
        ArgumentException.ThrowIfNullOrWhiteSpace(table.Schema);
        ArgumentException.ThrowIfNullOrWhiteSpace(table.Table);

        return DeleteCatalogEntryAsync(
            new(
                $"/api/v1/admin/connections/{Uri.EscapeDataString(table.ConnectionId)}/tables/{Uri.EscapeDataString(table.Schema)}/{Uri.EscapeDataString(table.Table)}",
                CatalogDeletionRoutes.DeleteImportedTable,
                ReadImportedTableReferences),
            cancellationToken);
    }

    private Task<HonuaAdminEndpointResult<HonuaAdminCatalogDeletionOutcome>> DeleteCatalogEntryAsync(
        CatalogDeletionRequest deletion,
        CancellationToken cancellationToken)
    {
        var call = new AdminEndpointCall<HonuaAdminCatalogDeletionOutcome>(
            () => Request(HttpMethod.Delete, deletion.Path),
            deletion.Contract,
            new AdminResponseHandling<HonuaAdminCatalogDeletionOutcome>(
                CatalogDeletionRefusal(deletion.ReadReferences),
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

    // A 409 that names references is an answer, not a failure: the server kept what was to be deleted and says why.
    private static AdminResponseReader<HonuaAdminCatalogDeletionOutcome> CatalogDeletionRefusal(
        Func<string, IReadOnlyList<HonuaAdminCatalogReference>?> readReferences) =>
        async (contract, response, cancellationToken) =>
        {
            var payload = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.Conflict && readReferences(payload) is { Count: > 0 } references)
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

    private static IReadOnlyList<HonuaAdminCatalogReference>? ReadConflictReferences(string payload) =>
        ReadConflictData<CatalogDeletionConflict>(payload)?.References;

    private static IReadOnlyList<HonuaAdminCatalogReference>? ReadImportedTableReferences(string payload) =>
        ReadConflictData<ImportedTableConflict>(payload)?.References
            .Select(layer => new HonuaAdminCatalogReference
            {
                Kind = LayerReferenceKind,
                Id = layer.StorageLayerId.ToString(CultureInfo.InvariantCulture),
                Name = layer.LayerName
            })
            .ToArray();

    private static T? ReadConflictData<T>(string payload)
        where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<HonuaAdminApiResponse<T>>(payload, JsonOptions)?.Data;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
