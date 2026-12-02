using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

public sealed class UnsupportedConsoleServerRuntimeSettingsOperation : IConsoleServerRuntimeSettingsOperation
{
    public Task<ConsoleServerRuntimeSettings> GetRuntimeSettingsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(ConsoleServerRuntimeSettings.Unbound(
            "Connect to a live Honua server to edit runtime server settings.",
            supported: false));

    public Task<ConsoleServerRuntimeSettingsSaveResult> SaveRuntimeSettingsAsync(
        ConsoleServerRuntimeSettingsUpdate update,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new ConsoleServerRuntimeSettingsSaveResult
        {
            Succeeded = false,
            Unsupported = true,
            State = "Unsupported",
            Detail = "Runtime server settings cannot be edited in offline mode."
        });

    public Task<ConsoleCorsPolicy> GetCorsPolicyAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(ConsoleCorsPolicy.Unbound(
            "Connect to a live Honua server to manage CORS allowed origins.",
            supported: false));

    public Task<ConsoleCorsPolicySaveResult> SaveCorsPolicyAsync(
        ConsoleCorsPolicyUpdate update,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new ConsoleCorsPolicySaveResult
        {
            Succeeded = false,
            Unsupported = true,
            State = "Unsupported",
            Detail = "CORS allowed origins cannot be edited in offline mode."
        });
}
