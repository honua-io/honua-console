using System.Text.Json;
using System.Text.Json.Serialization;

namespace Honua.Console.Contracts;

// SHIM: Honua.Sdk.Admin 6.4.0 API-key models carry neither `kind` nor the restrictions update.
// Remove this file when the SDK projects both.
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

    // Any of these can be a restriction that a save would leave out.
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? UnknownMembers { get; init; }
}

public sealed class AdminApiKeySecretResponse
{
    public required AdminApiKeyResponse ApiKey { get; init; }

    public required string Key { get; init; }
}
