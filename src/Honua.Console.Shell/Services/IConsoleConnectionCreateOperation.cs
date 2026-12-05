using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

public interface IConsoleConnectionCreateOperation
{
    Task<ConsoleConnectionProviderAvailability> GetProviderAvailabilityAsync(
        CancellationToken cancellationToken = default);

    Task<ConsoleConnectionCreateResult> CreateAsync(
        ConsoleConnectionCreateCommand command,
        CancellationToken cancellationToken = default);

    // Tests the draft against the server and does not persist it.
    Task<ConsoleConnectionTestOutcome> TestAsync(
        ConsoleConnectionCreateCommand command,
        CancellationToken cancellationToken = default);

    // Tests a saved connection and the server persists the resulting health.
    Task<ConsoleConnectionTestOutcome> TestExistingAsync(
        string connectionId,
        CancellationToken cancellationToken = default);

    Task<ConsoleConnectionDetail?> GetDetailAsync(
        string connectionId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<ConsoleConnectionDetail?>(null);

    Task<ConsoleConnectionCreateResult> UpdateAsync(
        string connectionId,
        ConsoleConnectionUpdateCommand command,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(ConsoleConnectionCreateResult.Fail(
            "Unsupported",
            "Updating connections is not supported by this server binding."));

    Task<ConsoleConnectionDeleteResult> DeleteAsync(
        string connectionId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(ConsoleConnectionDeleteResult.Fail(
            "Unsupported",
            "Deleting connections is not supported by this server binding."));

    Task<ConsoleDatabaseDiscoveryResult> DiscoverDatabasesAsync(
        ConsoleConnectionCreateCommand command,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(ConsoleDatabaseDiscoveryResult.NotSupported(
            "Database discovery is not supported by this server. Enter the database name manually."));
}
