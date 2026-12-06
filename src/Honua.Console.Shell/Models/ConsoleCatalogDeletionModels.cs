using Honua.Console.Contracts;

namespace Honua.Console.Shell.Models;

// One published layer, or one whole service, on the connection that stores it.
public sealed record ConsoleCatalogDeletionTarget
{
    private ConsoleCatalogDeletionTarget(string connectionId)
    {
        ConnectionId = connectionId;
    }

    public string ConnectionId { get; }

    public int? StorageLayerId { get; private init; }

    public string? ServiceName { get; private init; }

    public static ConsoleCatalogDeletionTarget Layer(string connectionId, int storageLayerId) =>
        new(connectionId) { StorageLayerId = storageLayerId };

    public static ConsoleCatalogDeletionTarget Service(string connectionId, string serviceName) =>
        new(connectionId) { ServiceName = serviceName };
}

public sealed record ConsoleCatalogDeletionResult : ConsoleOperationResult<ConsoleCatalogDeletionResult>
{
    public IReadOnlyList<HonuaAdminCatalogReference> References { get; init; } = [];
}

// What a Delete action names in its confirmation, and where Console goes once it is gone.
public sealed record CatalogDeletionSubject(string Kind, string Name, string AfterDeleteHref)
{
    public ConsoleCatalogDeletionTarget? Target { get; init; }

    public string? UnavailableReason { get; init; }
}
