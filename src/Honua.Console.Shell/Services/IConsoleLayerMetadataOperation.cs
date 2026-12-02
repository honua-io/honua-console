using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

public interface IConsoleLayerMetadataOperation
{
    Task<ConsoleLayerSettingsSnapshot> GetSettingsAsync(
        string? serviceName,
        int layerId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(ConsoleLayerSettingsSnapshot.Unavailable());

    Task<ConsoleSetLayerMetadataResult> SetEditingAsync(
        ConsoleLayerEditingChange change,
        CancellationToken cancellationToken = default);
}
