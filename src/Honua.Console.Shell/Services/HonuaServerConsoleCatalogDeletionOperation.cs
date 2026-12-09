using Honua.Console.Contracts;
using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

public sealed class HonuaServerConsoleCatalogDeletionOperation(IHonuaAdminOperateClient client) : IConsoleCatalogDeletionOperation
{
    public async Task<ConsoleCatalogDeletionResult> DeleteAsync(
        ConsoleCatalogDeletionTarget target,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);

        var result = target switch
        {
            { StorageLayerId: { } storageLayerId } => await client.DeleteLayerAsync(target.ConnectionId, storageLayerId, cancellationToken).ConfigureAwait(false),
            { ImportedTable: { } table } => await client.DeleteImportedTableAsync(table, cancellationToken).ConfigureAwait(false),
            _ => await client.DeleteServiceAsync(target.ConnectionId, target.ServiceName!, cancellationToken).ConfigureAwait(false)
        };

        return result switch
        {
            { Data.Deleted: not null } => new() { Succeeded = true, State = "Deleted", Detail = DeletedDetail(target) },
            { Data.References.Count: > 0 } refused => new()
            {
                State = "In use",
                Detail = refused.Data.Message ?? "Still in use. Remove these references first.",
                References = refused.Data.References
            },
            _ => Failed(result.Issue)
        };
    }

    private static ConsoleCatalogDeletionResult Failed(HonuaAdminEndpointIssue? issue) => new()
    {
        State = issue?.State ?? "Unavailable",
        Detail = issue?.StatusCode is 404 ? "It was not found; it may already be deleted." : issue?.Detail ?? "Could not delete it."
    };

    private static string DeletedDetail(ConsoleCatalogDeletionTarget target) => target switch
    {
        { StorageLayerId: not null } => "Layer deleted.",
        { ImportedTable: { } table } => $"Table {table.Schema}.{table.Table} deleted.",
        _ => $"Service {target.ServiceName} deleted."
    };
}
