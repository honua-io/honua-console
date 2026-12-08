using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

public sealed class UnsupportedConsoleCatalogDeletionOperation : IConsoleCatalogDeletionOperation
{
    public Task<ConsoleCatalogDeletionResult> DeleteAsync(
        ConsoleCatalogDeletionTarget target,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(ConsoleCatalogDeletionResult.MissingBinding(
            "Configure Honua:Server:BaseUrl or HONUA_SERVER_BASE_URL so Console can delete layers, services and imported tables on honua-server."));
}
