namespace Honua.Console.Contracts;

// ── OIDC / SSO Providers ─────────────────────────────────────────────────────

public sealed class AdminOidcProviderResponse
{
    public Guid ProviderId { get; init; }

    public required string Name { get; init; }

    public required string ProviderType { get; init; }

    public required string Authority { get; init; }

    public required string ClientId { get; init; }

    public bool Enabled { get; init; }

    public bool IsHealthy { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset UpdatedAt { get; init; }

    public DateTimeOffset? LastHealthCheck { get; init; }
}

public sealed class CreateAdminOidcProviderRequest
{
    public required string Name { get; init; }

    public required string ProviderType { get; init; }

    public required string Authority { get; init; }

    public required string ClientId { get; init; }

    public string? ClientSecret { get; init; }

    public bool Enabled { get; init; } = true;
}

public sealed class UpdateAdminOidcProviderRequest
{
    public string? Name { get; init; }

    public string? Authority { get; init; }

    public string? ClientId { get; init; }

    public string? ClientSecret { get; init; }

    public bool? Enabled { get; init; }
}

public sealed class AdminOidcProviderTestResponse
{
    public Guid ProviderId { get; init; }

    public bool IsReachable { get; init; }

    public required string Message { get; init; }

    public DateTimeOffset TestedAt { get; init; }
}

public sealed class AdminSettingsRevisionResponse
{
    public long RevisionId { get; init; }

    public required string Change { get; init; }

    public long? DocumentRevision { get; init; }

    public long Generation { get; init; }

    public long? RestoredFrom { get; init; }

    public DateTimeOffset ChangedAt { get; init; }
}

public sealed class UndoAdminSettingsChangeRequest
{
    public long? ExpectedRevisionId { get; init; }
}

// ── OAuth2 Clients & Scopes ──────────────────────────────────────────────────

public sealed record AdminOperatorScopeDefinition(string Scope, string Label, string Description);

public static class AdminOperatorScopeCatalog
{
    public static IReadOnlyList<AdminOperatorScopeDefinition> SupportedScopes { get; } =
    [
        new("honua.mcp.full", "Full MCP Access", "All discovery, read, write, execute, promote, publish, and rollback operations."),
        new("honua.mcp.discover", "Discover", "List services, layers, connections, and server capabilities."),
        new("honua.mcp.read", "Read", "Read layer schemas, metadata, and operational state (includes Discover)."),
        new("honua.mcp.create", "Create", "Create resources, layers, or configuration entries."),
        new("honua.mcp.update", "Update", "Modify existing resources, styles, fields, and metadata."),
        new("honua.mcp.delete", "Delete", "Remove resources or configuration entries."),
        new("honua.mcp.execute", "Execute", "Run read-only geoprocessing and analysis tools."),
        new("honua.mcp.execute.mutating", "Execute (Mutating)", "Run geoprocessing tools that modify data or layers."),
        new("honua.mcp.execute.customcode", "Execute (Custom Code)", "Run custom scripts or user-supplied execution steps."),
        new("honua.mcp.promote", "Promote", "Promote staged changes across environments."),
        new("honua.mcp.publish", "Publish", "Publish tables, files, or services to endpoints."),
        new("honua.mcp.rollback", "Rollback", "Roll back releases or undo configuration revisions."),
    ];
}

public sealed class CreateAdminOAuthClientRequest
{
    public required string Name { get; init; }

    public string ClientType { get; init; } = "confidential";

    public IReadOnlyList<string> AllowedGrantTypes { get; init; } = [];

    public IReadOnlyList<string> RedirectUris { get; init; } = [];

    public IReadOnlyList<string> AllowedScopes { get; init; } = [];

    public DateTimeOffset? ExpiresAt { get; init; }
}

public sealed class AdminOAuthClientResponse
{
    public Guid Id { get; init; }

    public required string ClientId { get; init; }

    public required string ClientType { get; init; }

    public required string Name { get; init; }

    public string? SecretPrefix { get; init; }

    public IReadOnlyList<string> AllowedGrantTypes { get; init; } = [];

    public IReadOnlyList<string> RedirectUris { get; init; } = [];

    public IReadOnlyList<string> AllowedScopes { get; init; } = [];

    public required string Status { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset UpdatedAt { get; init; }

    public DateTimeOffset? ExpiresAt { get; init; }

    public DateTimeOffset? LastUsedAt { get; init; }

    public string? CreatedBy { get; init; }
}

public sealed class AdminOAuthClientSecretResponse
{
    public required AdminOAuthClientResponse Client { get; init; }

    public string? ClientSecret { get; init; }
}

// ── Row-Level Security (RLS) & Field-Mask Policies ───────────────────────────

public sealed class AdminRlsPolicyResponse
{
    public Guid PolicyId { get; init; }

    public required string Role { get; init; }

    public required string Service { get; init; }

    public required string Layer { get; init; }

    public required string Attribute { get; init; }

    public required string ClaimType { get; init; }

    public required string Comparison { get; init; }

    public string? FilterExpression { get; init; }

    public string? AreaGeometry { get; init; }

    public string? Description { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset UpdatedAt { get; init; }
}

public sealed class CreateAdminRlsPolicyRequest
{
    public required string Role { get; init; }

    public required string Service { get; init; }

    public required string Layer { get; init; }

    public required string Attribute { get; init; }

    public required string ClaimType { get; init; }

    public string? Comparison { get; init; }

    public string? FilterExpression { get; init; }

    public string? AreaGeometry { get; init; }

    public string? Description { get; init; }
}

public sealed class AdminFieldMaskPolicyResponse
{
    public Guid PolicyId { get; init; }

    public required string Role { get; init; }

    public required string Service { get; init; }

    public required string Layer { get; init; }

    public required string Attribute { get; init; }

    public string? Description { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset UpdatedAt { get; init; }
}

public sealed class CreateAdminFieldMaskPolicyRequest
{
    public required string Role { get; init; }

    public required string Service { get; init; }

    public required string Layer { get; init; }

    public required string Attribute { get; init; }

    public string? Description { get; init; }
}

public sealed class AdminSecurityRoleSummary
{
    public Guid RoleId { get; init; }

    public string? Name { get; init; }

    public string? Description { get; init; }
}
