using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

public interface IConsoleServerRuntimeSettingsOperation
{
    Task<ConsoleServerRuntimeSettings> GetRuntimeSettingsAsync(CancellationToken cancellationToken = default);
    Task<ConsoleServerRuntimeSettingsSaveResult> SaveRuntimeSettingsAsync(ConsoleServerRuntimeSettingsUpdate update, CancellationToken cancellationToken = default);
    Task<ConsoleCorsPolicy> GetCorsPolicyAsync(CancellationToken cancellationToken = default);
    Task<ConsoleCorsPolicySaveResult> SaveCorsPolicyAsync(ConsoleCorsPolicyUpdate update, CancellationToken cancellationToken = default);
}
