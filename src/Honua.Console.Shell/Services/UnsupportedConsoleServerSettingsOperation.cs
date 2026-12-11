using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

public sealed class UnsupportedConsoleServerSettingsOperation : IConsoleServerSettingsOperation
{
    public Task<ConsoleServerSettings> GetServerSettingsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(ConsoleServerSettings.Unbound(
            "Connect to a live Honua server to manage server defaults."));

    public Task<ConsoleServerSettingsSaveResult> SaveServerSettingsAsync(
        ConsoleServerSettingsUpdate update,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new ConsoleServerSettingsSaveResult
        {
            Succeeded = false,
            Unsupported = true,
            State = "Unsupported",
            Detail = "Server defaults cannot be edited in offline mode."
        });
}
