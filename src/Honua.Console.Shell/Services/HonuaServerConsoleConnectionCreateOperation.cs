using System.Text.Json;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

public sealed class HonuaServerConsoleConnectionCreateOperation : IConsoleConnectionCreateOperation
{
    private readonly IHonuaAdminOperateClient _client;

    public HonuaServerConsoleConnectionCreateOperation(IHonuaAdminOperateClient client)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
    }

    public async Task<ConsoleConnectionProviderAvailability> GetProviderAvailabilityAsync(
        CancellationToken cancellationToken = default)
    {
        var result = await _client.GetConnectionProviderManifestAsync(cancellationToken).ConfigureAwait(false);
        if (result.Issue is { } issue)
        {
            return new ConsoleConnectionProviderAvailability
            {
                UnavailableReason = issue.Detail,
                FailureStatus = issue.State == "Missing permission"
                    ? OperateSectionStatus.Forbidden
                    : Enum.TryParse<OperateSectionStatus>(issue.State, out var status)
                        ? status : OperateSectionStatus.Unavailable
            };
        }

        var manifest = result.Data;
        if (manifest.ValueKind != JsonValueKind.Object
            || !manifest.TryGetProperty("schemaVersion", out var schema)
            || schema.ValueKind != JsonValueKind.String || schema.GetString() != "honua.capability_manifest.v1")
        {
            return ConsoleConnectionProviderAvailability.Unavailable;
        }

        if (!manifest.TryGetProperty("dataStores", out var stores))
        {
            return new ConsoleConnectionProviderAvailability();
        }

        if (stores.ValueKind != JsonValueKind.Object
            || !stores.TryGetProperty("installedProviders", out var providers)
            || providers.ValueKind != JsonValueKind.Array
            || providers.EnumerateArray().Any(provider => provider.ValueKind != JsonValueKind.String
                || string.IsNullOrWhiteSpace(provider.GetString())))
        {
            return ConsoleConnectionProviderAvailability.Unavailable;
        }

        return new ConsoleConnectionProviderAvailability
        {
            InstalledProviders = providers.EnumerateArray().Select(provider => provider.GetString()!).ToArray(),
            FullImageTagSuffix = ReadString(stores, "fullImageTagSuffix"),
            DocumentationHref = SafeDocumentationHref(ReadString(stores, "documentationHref"))
        };
    }

    private static string? ReadString(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;

    private static string? SafeDocumentationHref(string? href) =>
        Uri.TryCreate(href, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
            && uri.UserInfo.Length == 0 ? uri.AbsoluteUri : null;

    public async Task<ConsoleConnectionCreateResult> CreateAsync(
        ConsoleConnectionCreateCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        var result = await _client
            .CreateConnectionAsync(ToRequest(command), cancellationToken)
            .ConfigureAwait(false);

        if (result.Data is { } connection)
        {
            return new ConsoleConnectionCreateResult
            {
                Succeeded = true,
                State = "Created",
                Detail = "The connection is persisted on honua-server and ready for resources and services.",
                ConnectionId = connection.ConnectionId == Guid.Empty
                    ? null
                    : connection.ConnectionId.ToString(),
                Name = connection.Name ?? command.Name
            };
        }

        var issue = result.Issue;
        return new ConsoleConnectionCreateResult
        {
            Succeeded = false,
            State = issue?.State ?? "Unavailable",
            Detail = issue?.Detail ?? "The Honua server did not accept the connection-create request.",
            FieldErrors = MapFieldErrors(issue)
        };
    }

    public async Task<ConsoleConnectionTestOutcome> TestAsync(
        ConsoleConnectionCreateCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        var result = await _client
            .TestDraftConnectionAsync(ToRequest(command), cancellationToken)
            .ConfigureAwait(false);

        var outcome = MapTestOutcome(result);
        return outcome is { Tested: true, IsHealthy: false } && !command.SslRequired
            ? outcome with { Detail = $"{outcome.Detail} SSL mode is {command.SslMode}: many managed PostgreSQL services refuse unencrypted connections, so try Require." }
            : outcome;
    }

    public async Task<ConsoleConnectionTestOutcome> TestExistingAsync(
        string connectionId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionId);

        var result = await _client
            .TestConnectionAsync(connectionId, cancellationToken)
            .ConfigureAwait(false);

        return MapTestOutcome(result);
    }

    private static ConsoleConnectionTestOutcome MapTestOutcome(
        HonuaAdminEndpointResult<HonuaAdminConnectionTestResult> result)
    {
        if (result.Data is { } test)
        {
            return new ConsoleConnectionTestOutcome
            {
                Tested = true,
                IsHealthy = test.IsHealthy,
                State = test.IsHealthy ? "Healthy" : "Unhealthy",
                Detail = test.Message ?? (test.IsHealthy
                    ? "honua-server opened the connection successfully."
                    : "honua-server could not open the connection with the supplied target and credentials.")
            };
        }

        var issue = result.Issue;
        return new ConsoleConnectionTestOutcome
        {
            Tested = false,
            IsHealthy = false,
            State = issue?.State ?? "Unavailable",
            Detail = issue?.Detail ?? "The Honua server did not accept the connection-test request.",
            FieldErrors = MapFieldErrors(issue)
        };
    }

    private static HonuaAdminCreateConnectionRequest ToRequest(ConsoleConnectionCreateCommand command)
    {
        var usesSecret = command.UsesSecretReference;
        return new HonuaAdminCreateConnectionRequest
        {
            Name = command.Name,
            Description = command.Description,
            // With a secret reference the resolved secret holds the full connection string, so host/port/db/user/
            // password are omitted; the server treats the secret as the source of truth.
            Host = usesSecret ? null : command.Host,
            Port = usesSecret ? null : command.Port,
            DatabaseName = usesSecret ? null : command.DatabaseName,
            Username = usesSecret ? null : command.Username,
            Password = usesSecret ? null : command.Password,
            SecretReference = usesSecret ? command.SecretReference : null,
            SecretType = usesSecret ? command.SecretType : null,
            Provider = command.Provider,
            SslRequired = command.SslRequired,
            SslMode = command.SslMode
        };
    }

    private static IReadOnlyList<ConsoleConnectionCreateFieldError> MapFieldErrors(HonuaAdminEndpointIssue? issue) =>
        (issue?.FieldErrors ?? [])
            .Select(error => new ConsoleConnectionCreateFieldError(
                error.Code,
                error.Message,
                error.Path,
                error.FieldId,
                error.Severity))
            .ToArray();
}
