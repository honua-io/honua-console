using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

// Deleting a layer, a service or an unpublished imported table is administration by a person; agents cannot call it.
public interface IConsoleCatalogDeletionOperation
{
    Task<ConsoleCatalogDeletionResult> DeleteAsync(
        ConsoleCatalogDeletionTarget target,
        CancellationToken cancellationToken = default);
}
