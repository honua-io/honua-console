using Honua.Console.Contracts;
using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

public sealed class HonuaServerConsoleTimeInfoOperation : IConsoleTimeInfoOperation
{
    private readonly IHonuaAdminOperateClient _client;

    public HonuaServerConsoleTimeInfoOperation(IHonuaAdminOperateClient client)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
    }

    public async Task<ConsoleServiceTimeInfo> GetTimeInfoAsync(
        string serviceName,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceName);

        var result = await _client.GetServiceSettingsAsync(serviceName, cancellationToken).ConfigureAwait(false);
        if (result.Data is { } settings)
        {
            return new ConsoleServiceTimeInfo
            {
                Bound = true,
                ServiceName = settings.ServiceName ?? serviceName,
                StartTimeField = settings.TimeInfo?.StartTimeField,
                EndTimeField = settings.TimeInfo?.EndTimeField,
                TrackIdField = settings.TimeInfo?.TrackIdField,
            };
        }

        return ConsoleServiceTimeInfo.Unbound(
            serviceName,
            result.Issue?.Detail ?? "The Honua server did not return settings for this service.");
    }
}
