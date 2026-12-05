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

    public async Task<ConsoleConnectionDetail?> GetDetailAsync(
        string connectionId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(connectionId))
        {
            return null;
        }

        var result = await _client.GetConnectionDetailAsync(connectionId, cancellationToken).ConfigureAwait(false);
        if (result.Data is not { } detail)
        {
            return null;
        }

        return new ConsoleConnectionDetail
        {
            ConnectionId = detail.ConnectionId == Guid.Empty ? connectionId : detail.ConnectionId.ToString("D"),
            Name = detail.Name ?? connectionId,
            Description = detail.Description,
            Host = detail.Host,
            Port = detail.Port ?? 5432,
            DatabaseName = detail.DatabaseName,
            Username = detail.Username,
            Provider = detail.Provider ?? "postgis",
            SslRequired = detail.SslRequired ?? false,
            SslMode = string.IsNullOrWhiteSpace(detail.SslMode) ? "Prefer" : detail.SslMode,
            StorageType = detail.StorageType,
            CredentialReference = detail.CredentialReference,
            IsActive = detail.IsActive ?? true
        };
    }

    public async Task<ConsoleConnectionCreateResult> UpdateAsync(
        string connectionId,
        ConsoleConnectionUpdateCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionId);
        ArgumentNullException.ThrowIfNull(command);

        var request = ToUpdateRequest(command);

        var result = await _client.UpdateConnectionAsync(connectionId, request, cancellationToken).ConfigureAwait(false);
        if (result.Data is { } updated)
        {
            return new ConsoleConnectionCreateResult
            {
                Succeeded = true,
                State = "Updated",
                Detail = "Connection settings saved.",
                ConnectionId = updated.ConnectionId == Guid.Empty ? connectionId : updated.ConnectionId.ToString("D"),
                Name = updated.Name
            };
        }

        var issue = result.Issue;
        if (IsUnsupportedStatus(issue))
        {
            return new ConsoleConnectionCreateResult
            {
                Succeeded = false,
                State = "Unsupported",
                Detail = "This server version does not support editing connections in place."
            };
        }

        return new ConsoleConnectionCreateResult
        {
            Succeeded = false,
            State = issue?.State ?? "Unavailable",
            Detail = issue?.Detail ?? "Could not update the connection.",
            FieldErrors = MapFieldErrors(issue)
        };
    }

    public async Task<ConsoleConnectionDeleteResult> DeleteAsync(
        string connectionId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionId);

        var result = await _client.DeleteConnectionAsync(connectionId, cancellationToken).ConfigureAwait(false);
        if (result.Issue is null && result.Data)
        {
            return ConsoleConnectionDeleteResult.Ok("Deleted", "Connection deleted.");
        }

        var issue = result.Issue;
        if (IsUnsupportedStatus(issue))
        {
            return ConsoleConnectionDeleteResult.Fail(
                "Unsupported",
                "This server version does not support deleting connections.");
        }

        return ConsoleConnectionDeleteResult.Fail(
            issue?.State ?? "Unavailable",
            issue?.Detail ?? "Could not delete the connection.");
    }

    public async Task<ConsoleDatabaseDiscoveryResult> DiscoverDatabasesAsync(
        ConsoleConnectionCreateCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        var request = ToDiscoverRequest(command);

        var result = await _client.DiscoverDatabasesAsync(request, cancellationToken).ConfigureAwait(false);
        if (result.Data is { } discovered)
        {
            return Discovered(discovered);
        }

        var issue = result.Issue;
        if (IsUnsupportedStatus(issue))
        {
            return ConsoleDatabaseDiscoveryResult.NotSupported(
                "This server version does not support database discovery. Enter the database name manually.");
        }

        return ConsoleDatabaseDiscoveryResult.Failed(
            issue?.State ?? "Unavailable",
            issue?.Detail ?? "Could not list databases from the server.");
    }

    private static HonuaAdminUpdateConnectionRequest ToUpdateRequest(ConsoleConnectionUpdateCommand command) => new()
    {
        Description = command.Description,
        Host = command.Host,
        Port = command.Port,
        DatabaseName = command.DatabaseName,
        Username = command.Username,
        Password = string.IsNullOrWhiteSpace(command.Password) ? null : command.Password,
        SslRequired = command.SslRequired,
        SslMode = command.SslMode,
        IsActive = command.IsActive,
        SecretReference = string.IsNullOrWhiteSpace(command.SecretReference) ? null : command.SecretReference,
        SecretType = string.IsNullOrWhiteSpace(command.SecretType) ? null : command.SecretType
    };

    private static HonuaAdminDiscoverDatabasesRequest ToDiscoverRequest(ConsoleConnectionCreateCommand command)
    {
        var usesSecret = command.UsesSecretReference;
        return new HonuaAdminDiscoverDatabasesRequest
        {
            Provider = command.Provider,
            Host = usesSecret ? null : command.Host,
            Port = usesSecret ? null : command.Port,
            Username = usesSecret ? null : command.Username,
            Password = usesSecret ? null : command.Password,
            SslRequired = ConsoleSslModes.Encrypts(command.SslMode),
            SslMode = command.SslMode,
            SecretReference = usesSecret ? command.SecretReference : null,
            SecretType = usesSecret ? command.SecretType : null
        };
    }

    private static ConsoleDatabaseDiscoveryResult Discovered(HonuaAdminDiscoverDatabasesResponse discovered)
    {
        var databases = (discovered.Databases ?? [])
            .Where(database => !string.IsNullOrWhiteSpace(database))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(database => database, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        return new ConsoleDatabaseDiscoveryResult
        {
            Succeeded = true,
            State = "Discovered",
            Detail = databases.Length == 0
                ? "Connected, but no databases were listed. You can still type a database name manually."
                : $"Found {databases.Length} database{(databases.Length == 1 ? string.Empty : "s")}.",
            Databases = databases
        };
    }

    private static bool IsUnsupportedStatus(HonuaAdminEndpointIssue? issue) =>
        issue is not null
        && (issue.StatusCode is 404 or 405 or 501
            || string.Equals(issue.State, "Unsupported", StringComparison.OrdinalIgnoreCase));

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
