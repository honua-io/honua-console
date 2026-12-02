namespace Honua.Console.Shell.Models;

public sealed record ConsoleConnectionCreateCommand
{
    public required string Name { get; init; }

    public string? Description { get; init; }

    // "password" sends inline credentials. "secret" sends SecretReference.
    public string CredentialSource { get; init; } = "password";

    public string? Host { get; init; }

    public int Port { get; init; } = 5432;

    public string? DatabaseName { get; init; }

    public string? Username { get; init; }

    public string? Password { get; init; }

    // A reference such as env:NAME or aws:secretsmanager:NAME. SecretType is the prefix: env, aws, or azure.
    public string? SecretReference { get; init; }

    public string? SecretType { get; init; }

    public string Provider { get; init; } = "postgis";

    public bool SslRequired { get; init; }

    public string SslMode { get; init; } = "Prefer";

    public bool UsesSecretReference =>
        string.Equals(CredentialSource, "secret", StringComparison.OrdinalIgnoreCase);

    public static bool RequiresEncryptedTransport(string? sslMode) =>
        !string.IsNullOrWhiteSpace(sslMode)
        && (string.Equals(sslMode.Trim(), "Require", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sslMode.Trim(), "VerifyCa", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sslMode.Trim(), "VerifyFull", StringComparison.OrdinalIgnoreCase));
}

public sealed record ConsoleConnectionDetail
{
    public required string ConnectionId { get; init; }

    public required string Name { get; init; }

    public string? Description { get; init; }

    public string? Host { get; init; }

    public int Port { get; init; } = 5432;

    public string? DatabaseName { get; init; }

    public string? Username { get; init; }

    public string Provider { get; init; } = "postgis";

    public bool SslRequired { get; init; }

    public string SslMode { get; init; } = "Prefer";

    public string? StorageType { get; init; }

    public string? CredentialReference { get; init; }

    public bool IsActive { get; init; } = true;
}

public sealed record ConsoleConnectionUpdateCommand
{
    public string? Description { get; init; }

    public string? Host { get; init; }

    public int? Port { get; init; }

    public string? DatabaseName { get; init; }

    public string? Username { get; init; }

    public string? Password { get; init; }

    public bool? SslRequired { get; init; }

    public string? SslMode { get; init; }

    public bool? IsActive { get; init; }

    public string? SecretReference { get; init; }

    public string? SecretType { get; init; }
}

public sealed record ConsoleConnectionCreateResult : ConsoleOperationResult<ConsoleConnectionCreateResult>
{
    public string? ConnectionId { get; init; }

    public string? Name { get; init; }

    public IReadOnlyList<ConsoleConnectionCreateFieldError> FieldErrors { get; init; } = [];

    public static ConsoleConnectionCreateResult Fail(string state, string? detail) => new()
    {
        Succeeded = false,
        State = state,
        Detail = detail
    };
}

public sealed record ConsoleConnectionDeleteResult : ConsoleOperationResult<ConsoleConnectionDeleteResult>
{
    public static ConsoleConnectionDeleteResult Ok(string state, string? detail) => new()
    {
        Succeeded = true,
        State = state,
        Detail = detail
    };

    public static ConsoleConnectionDeleteResult Fail(string state, string? detail) => new()
    {
        Succeeded = false,
        State = state,
        Detail = detail
    };
}

public sealed record ConsoleDatabaseDiscoveryResult
{
    public bool Succeeded { get; init; }

    public bool Unsupported { get; init; }

    public required string State { get; init; }

    public string? Detail { get; init; }

    public IReadOnlyList<string> Databases { get; init; } = [];

    public static ConsoleDatabaseDiscoveryResult NotSupported(string detail) => new()
    {
        Succeeded = false,
        Unsupported = true,
        State = "Unsupported",
        Detail = detail
    };

    public static ConsoleDatabaseDiscoveryResult Failed(string state, string? detail) => new()
    {
        Succeeded = false,
        State = state,
        Detail = detail
    };
}

public sealed record ConsoleConnectionCreateFieldError(
    string Code,
    string Message,
    string? Path = null,
    string? FieldId = null,
    string? Severity = null);

public sealed record ConsoleConnectionTestOutcome
{
    public bool Tested { get; init; }

    public bool IsHealthy { get; init; }

    public required string State { get; init; }

    public string? Detail { get; init; }

    public IReadOnlyList<ConsoleConnectionCreateFieldError> FieldErrors { get; init; } = [];

    public static ConsoleConnectionTestOutcome MissingBinding(string detail) => new()
    {
        Tested = false,
        IsHealthy = false,
        State = "Missing binding",
        Detail = detail
    };
}

/// <summary>
/// Builds and parses structured secret references (e.g. env:PROD_DB_DSN,
/// aws:secretsmanager:prod-db-creds, azure:keyvault:vault:secret) so operators
/// pick a secret store from a dropdown instead of memorizing prefix syntax.
/// </summary>
public static class SecretReferenceCodec
{
    public const string EnvStore = "env";
    public const string AwsStore = "aws:secretsmanager";
    public const string AzureStore = "azure:keyvault";

    public static string Build(string storePrefix, string secretPath)
    {
        var trimmedPath = (secretPath ?? string.Empty).Trim();
        if (trimmedPath.Length == 0)
        {
            return string.Empty;
        }

        // If the user pasted a full reference that already includes a known store prefix, preserve it as-is.
        if (trimmedPath.StartsWith("env:", StringComparison.OrdinalIgnoreCase)
            || trimmedPath.StartsWith("aws:", StringComparison.OrdinalIgnoreCase)
            || trimmedPath.StartsWith("azure:", StringComparison.OrdinalIgnoreCase))
        {
            return trimmedPath;
        }

        var prefix = string.IsNullOrWhiteSpace(storePrefix) ? EnvStore : storePrefix.Trim().TrimEnd(':');
        return $"{prefix}:{trimmedPath}";
    }

    public static (string StorePrefix, string SecretPath) Parse(string? reference)
    {
        var trimmed = (reference ?? string.Empty).Trim();
        if (trimmed.StartsWith("aws:secretsmanager:", StringComparison.OrdinalIgnoreCase))
        {
            return (AwsStore, trimmed["aws:secretsmanager:".Length..]);
        }

        if (trimmed.StartsWith("azure:keyvault:", StringComparison.OrdinalIgnoreCase))
        {
            return (AzureStore, trimmed["azure:keyvault:".Length..]);
        }

        if (trimmed.StartsWith("env:", StringComparison.OrdinalIgnoreCase))
        {
            return (EnvStore, trimmed["env:".Length..]);
        }

        return (EnvStore, trimmed);
    }

    public static string? ExtractSecretType(string? reference)
    {
        var trimmed = (reference ?? string.Empty).Trim();
        var colon = trimmed.IndexOf(':');
        return colon > 0 ? trimmed[..colon].ToLowerInvariant() : null;
    }
}
