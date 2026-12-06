namespace Honua.Console.Contracts;

// SHIM: API-key models match the Admin SDK plus `kind`, which Honua.Sdk.Admin 6.4.0 does not carry.
// Remove this file when the SDK projects it.
public sealed class CreateAdminApiKeyRequest
{
    public required string Name { get; init; }

    public IReadOnlyList<string> Permissions { get; init; } = [];

    public string? Kind { get; init; }

    public DateTimeOffset? ExpiresAt { get; init; }

    public IReadOnlyList<string>? AllowedReferrers { get; init; }

    public IReadOnlyList<string>? AllowedIpRanges { get; init; }
}

public sealed class UpdateAdminApiKeyRestrictionsRequest
{
    public IReadOnlyList<string>? AllowedReferrers { get; init; }

    public IReadOnlyList<string>? AllowedIpRanges { get; init; }
}

public sealed record AdminApiKeyRestrictionsUpdate(Guid Id, UpdateAdminApiKeyRestrictionsRequest Restrictions);

public sealed class AdminApiKeyResponse
{
    public Guid Id { get; init; }

    public required string Name { get; init; }

    public required string KeyPrefix { get; init; }

    public string Kind { get; init; } = "standard";

    public IReadOnlyList<string> Permissions { get; init; } = [];

    public required string Status { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset UpdatedAt { get; init; }

    public DateTimeOffset? ExpiresAt { get; init; }

    public DateTimeOffset? LastUsedAt { get; init; }

    public DateTimeOffset? RotatedAt { get; init; }

    public DateTimeOffset? RevokedAt { get; init; }

    public string? CreatedBy { get; init; }

    public IReadOnlyList<string>? AllowedReferrers { get; init; }

    public IReadOnlyList<string>? AllowedIpRanges { get; init; }
}

public sealed class AdminApiKeySecretResponse
{
    public required AdminApiKeyResponse ApiKey { get; init; }

    public required string Key { get; init; }
}
