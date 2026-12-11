using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

public interface IConsoleServerSettingsOperation
{
    Task<ConsoleServerSettings> GetServerSettingsAsync(CancellationToken cancellationToken = default);
    Task<ConsoleServerSettingsSaveResult> SaveServerSettingsAsync(ConsoleServerSettingsUpdate update, CancellationToken cancellationToken = default);
}
