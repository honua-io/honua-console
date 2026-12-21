using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.IntegrationTests;

internal sealed class RecordingServiceConfiguration(ServiceSettingsView settings) : IServiceConfigurationOperation
{
    public ServiceSettingsView Settings { get; set; } = settings;

    public IReadOnlyList<string>? EnabledAfterUpdate { get; init; }

    public ServiceConfigurationResult? ProtocolsResult { get; init; }

    public ServiceConfigurationResult? AccessPolicyResult { get; init; }

    public Task? ProtocolsGate { get; init; }

    public Task? SettingsGate { get; init; }

    public ServiceProtocolsCommand? LastProtocols { get; private set; }

    public ServiceAccessPolicyCommand? LastAccessPolicy { get; private set; }

    public async Task<ServiceSettingsView> GetSettingsAsync(string serviceName, CancellationToken cancellationToken = default)
    {
        if (SettingsGate is not null)
        {
            await SettingsGate;
        }

        return Settings;
    }

    public async Task<ServiceConfigurationResult> UpdateProtocolsAsync(ServiceProtocolsCommand command, CancellationToken cancellationToken = default)
    {
        LastProtocols = command;
        if (ProtocolsGate is not null)
        {
            await ProtocolsGate;
        }

        if (ProtocolsResult is not null)
        {
            return ProtocolsResult;
        }

        Settings = Settings with { EnabledProtocols = EnabledAfterUpdate ?? command.EnabledProtocols };
        return Updated();
    }

    public Task<ServiceConfigurationResult> UpdateAccessPolicyAsync(ServiceAccessPolicyCommand command, CancellationToken cancellationToken = default)
    {
        LastAccessPolicy = command;
        if (AccessPolicyResult is not null)
        {
            return Task.FromResult(AccessPolicyResult);
        }

        Settings = Settings with
        {
            HasAccessPolicy = true,
            AllowAnonymous = command.AllowAnonymous ?? Settings.AllowAnonymous,
            AllowedRoles = command.AllowedRoles ?? Settings.AllowedRoles,
        };
        return Task.FromResult(Updated());
    }

    public Task<ServiceConfigurationResult> SetLayerEnabledAsync(ServiceLayerEnableCommand command, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<ServiceConfigurationResult> UpdateMapServerSettingsAsync(ServiceMapServerSettingsCommand command, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    private ServiceConfigurationResult Updated() => new()
    {
        Succeeded = true,
        State = "Updated",
        ServiceName = Settings.ServiceName,
        EnabledProtocols = Settings.EnabledProtocols,
    };
}
