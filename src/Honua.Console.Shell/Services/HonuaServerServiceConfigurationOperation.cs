using System.Net;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

public sealed class HonuaServerServiceConfigurationOperation : IServiceConfigurationOperation
{
    private readonly IHonuaAdminOperateClient _client;

    public HonuaServerServiceConfigurationOperation(IHonuaAdminOperateClient client)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
    }

    public async Task<ServiceSettingsView> GetSettingsAsync(
        string serviceName,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceName);

        var result = await _client.GetServiceSettingsAsync(serviceName, cancellationToken).ConfigureAwait(false);
        if (result.Data is { } settings)
        {
            return new ServiceSettingsView
            {
                Bound = true,
                ServiceName = settings.ServiceName ?? serviceName,
                EnabledProtocols = settings.EnabledProtocols ?? [],
                AvailableProtocols = settings.AvailableProtocols ?? [],
                MetadataEtag = StrongTag(result.ETag),
                HasAccessPolicy = settings.AccessPolicy is not null,
                AllowAnonymous = settings.AccessPolicy?.AllowAnonymous ?? false,
                AllowAnonymousWrite = settings.AccessPolicy?.AllowAnonymousWrite ?? false,
                AllowedRoles = settings.AccessPolicy?.AllowedRoles ?? [],
                AllowedWriteRoles = settings.AccessPolicy?.AllowedWriteRoles ?? [],
                MapServer = MapServerView(settings.MapServer)
            };
        }

        return result.Issue is { } issue
            ? ServiceSettingsView.Unreadable(serviceName, OperateCapabilityState.FromIssue("Services", issue))
            : ServiceSettingsView.Unbound(serviceName, "The Honua server did not return settings for this service.");
    }

    public async Task<ServiceConfigurationResult> SetLayerEnabledAsync(
        ServiceLayerEnableCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        var result = await _client
            .SetLayerEnabledAsync(command.ConnectionId, command.LayerId, command.Enabled, command.ServiceName, cancellationToken)
            .ConfigureAwait(false);

        if (result.Data is { } layer)
        {
            var enabled = layer.Enabled ?? command.Enabled;
            return new ServiceConfigurationResult
            {
                Succeeded = true,
                State = enabled ? "Enabled" : "Disabled",
                Detail = enabled
                    ? "The layer is enabled and queryable through its FeatureServer endpoint."
                    : "The layer is disabled and no longer exposed through its FeatureServer endpoint.",
                LayerId = layer.LayerId,
                ServiceName = layer.ServiceName ?? command.ServiceName,
                Enabled = enabled
            };
        }

        return Failure(result.Issue);
    }

    public async Task<ServiceConfigurationResult> UpdateProtocolsAsync(
        ServiceProtocolsCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        var result = await _client
            .UpdateServiceProtocolsAsync(command.ServiceName, command.EnabledProtocols, cancellationToken)
            .ConfigureAwait(false);

        if (result.Data is { } settings)
        {
            return new ServiceConfigurationResult
            {
                Succeeded = true,
                State = "Updated",
                Detail = "The service's enabled protocols were updated on honua-server.",
                ServiceName = settings.ServiceName ?? command.ServiceName,
                EnabledProtocols = settings.EnabledProtocols ?? []
            };
        }

        return Failure(result.Issue);
    }

    public async Task<ServiceConfigurationResult> UpdateAccessPolicyAsync(
        ServiceAccessPolicyCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        var request = new HonuaAdminUpdateAccessPolicyRequest
        {
            ExpectedMetadataEtag = command.ExpectedMetadataEtag,
            AllowAnonymous = command.AllowAnonymous,
            AllowAnonymousWrite = command.AllowAnonymousWrite,
            AllowedRoles = command.AllowedRoles,
            AllowedWriteRoles = command.AllowedWriteRoles
        };

        var result = await _client
            .UpdateServiceAccessPolicyAsync(command.ServiceName, request, cancellationToken)
            .ConfigureAwait(false);

        if (result.Data is { } settings)
        {
            return new ServiceConfigurationResult
            {
                Succeeded = true,
                State = "Updated",
                Detail = "The service's access policy was updated on honua-server.",
                ServiceName = settings.ServiceName ?? command.ServiceName,
                EnabledProtocols = settings.EnabledProtocols ?? []
            };
        }

        return result.Issue is { StatusCode: (int)HttpStatusCode.Conflict }
            ? Failure(result.Issue) with
            {
                ChangedSinceRead = true,
                Detail = "honua-server has a newer version of its settings than this page read, so nothing was saved."
            }
            : Failure(result.Issue);
    }

    public async Task<ServiceConfigurationResult> UpdateMapServerSettingsAsync(
        ServiceMapServerSettingsCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        var request = new HonuaAdminUpdateMapServerSettingsRequest
        {
            MaxImageWidth = command.MaxImageWidth,
            MaxImageHeight = command.MaxImageHeight,
            DefaultImageWidth = command.DefaultImageWidth,
            DefaultImageHeight = command.DefaultImageHeight,
            DefaultDpi = command.DefaultDpi,
            DefaultFormat = command.DefaultFormat,
            DefaultTransparent = command.DefaultTransparent,
            MaxFeaturesPerLayer = command.MaxFeaturesPerLayer
        };

        var result = await _client
            .UpdateServiceMapServerSettingsAsync(command.ServiceName, request, cancellationToken)
            .ConfigureAwait(false);

        if (result.Data is { } settings)
        {
            return new ServiceConfigurationResult
            {
                Succeeded = true,
                State = "Updated",
                Detail = "The service's MapServer render settings were updated on honua-server.",
                ServiceName = settings.ServiceName ?? command.ServiceName,
                EnabledProtocols = settings.EnabledProtocols ?? []
            };
        }

        // The server PUT may answer 501 Not Implemented on a build that has not landed the MapServer-settings
        // write path (a known V2 gap). The client maps 501 -> "Unsupported"; surface that honestly with a
        // MapServer-specific message instead of fabricating a success (Console Patterns Charter section 11).
        if (result.Issue is { } issue
            && (issue.StatusCode == (int)HttpStatusCode.NotImplemented
                || string.Equals(issue.State, "Unsupported", StringComparison.OrdinalIgnoreCase)))
        {
            return new ServiceConfigurationResult
            {
                Succeeded = false,
                State = "Unsupported",
                Detail = "MapServer settings are not supported on this server "
                    + $"(it answered: {issue.Detail}).",
                ServiceName = command.ServiceName,
                FieldErrors = MapFieldErrors(issue)
            };
        }

        return Failure(result.Issue);
    }

    private static ServiceMapServerSettingsView? MapServerView(HonuaAdminMapServerSettingsResponse? settings) =>
        settings is null
            ? null
            : new ServiceMapServerSettingsView
            {
                MaxImageWidth = settings.MaxImageWidth,
                MaxImageHeight = settings.MaxImageHeight,
                DefaultImageWidth = settings.DefaultImageWidth,
                DefaultImageHeight = settings.DefaultImageHeight,
                DefaultDpi = settings.DefaultDpi,
                DefaultFormat = settings.DefaultFormat,
                DefaultTransparent = settings.DefaultTransparent,
                MaxFeaturesPerLayer = settings.MaxFeaturesPerLayer
            };

    // A compressing proxy marks the tag as weak; the server compares it with its own strong tag.
    private static string? StrongTag(string? etag) =>
        etag?.StartsWith("W/", StringComparison.Ordinal) == true ? etag[2..] : etag;

    private static ServiceConfigurationResult Failure(HonuaAdminEndpointIssue? issue) => new()
    {
        Succeeded = false,
        State = issue?.State ?? "Unavailable",
        Detail = issue?.Detail ?? "The Honua server did not accept the service-configuration request.",
        FieldErrors = MapFieldErrors(issue)
    };

    private static IReadOnlyList<ServiceConfigurationFieldError> MapFieldErrors(HonuaAdminEndpointIssue? issue) =>
        (issue?.FieldErrors ?? [])
            .Select(error => new ServiceConfigurationFieldError(
                error.Code,
                error.Message,
                error.Path,
                error.FieldId,
                error.Severity))
            .ToArray();
}
