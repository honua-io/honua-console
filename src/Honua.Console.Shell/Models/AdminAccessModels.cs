namespace Honua.Console.Shell.Models;

public sealed record AdminUserSummary
{
    public required string UserId { get; init; }

    public required string DisplayName { get; init; }

    public string? Email { get; init; }

    public string ProvisioningSource { get; init; } = "local";

    public Guid? ProviderId { get; init; }

    public bool IsActive { get; init; } = true;

    public IReadOnlyList<string> Roles { get; init; } = [];

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset UpdatedAt { get; init; }

    public string Initials
    {
        get
        {
            var source = !string.IsNullOrWhiteSpace(DisplayName) ? DisplayName : UserId;
            if (string.IsNullOrWhiteSpace(source)) return "?";
            var parts = source.Split([' ', '.', '_', '-', '@'], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2)
            {
                return string.Concat(char.ToUpperInvariant(parts[0][0]), char.ToUpperInvariant(parts[1][0]));
            }
            return source.Length >= 2
                ? source[..2].ToUpperInvariant()
                : source.ToUpperInvariant();
        }
    }
}

public sealed record AdminUserListResult
{
    public bool Bound { get; init; }

    public bool Succeeded { get; init; }

    public string? State { get; init; }

    public string? Detail { get; init; }

    public IReadOnlyList<AdminUserSummary> Users { get; init; } = [];

    public int TotalCount { get; init; }

    public static AdminUserListResult Unbound(string detail) => new()
    {
        Bound = false,
        Succeeded = false,
        State = "Missing binding",
        Detail = detail,
    };

    public static AdminUserListResult Failed(string state, string detail) => new()
    {
        Bound = true,
        Succeeded = false,
        State = state,
        Detail = detail,
    };
}

public sealed record AdminUserQuery
{
    public string? Source { get; init; }

    public string? Role { get; init; }

    public bool? IsActive { get; init; }
}

public sealed record AdminRoleUpdateRequest
{
    public required Guid RoleId { get; init; }

    public required string Name { get; init; }

    public string? Description { get; init; }
}

public sealed record CreateAdminUserRequest
{
    public required string Username { get; init; }

    public string? DisplayName { get; init; }

    public string? Email { get; init; }

    public required string Password { get; init; }

    public IReadOnlyList<string> Roles { get; init; } = ["viewer"];
}

public sealed record AdminPermissionGrant
{
    public required string Service { get; init; }

    public required string Layer { get; init; }

    public required string Operation { get; init; }
}

public sealed record AdminEffectivePermissions
{
    public required string UserId { get; init; }

    public IReadOnlyList<string> Roles { get; init; } = [];

    public IReadOnlyList<AdminPermissionGrant> Permissions { get; init; } = [];

    public DateTimeOffset ResolvedAt { get; init; }
}

public sealed record AdminRoleSummary
{
    public required Guid RoleId { get; init; }

    public required string Name { get; init; }

    public string? Description { get; init; }

    public bool IsBuiltIn { get; init; }

    public IReadOnlyList<AdminPermissionGrant> Permissions { get; init; } = [];

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset UpdatedAt { get; init; }
}

public sealed record AdminRoleListResult
{
    public bool Bound { get; init; }

    public bool Succeeded { get; init; }

    public string? State { get; init; }

    public string? Detail { get; init; }

    public IReadOnlyList<AdminRoleSummary> Roles { get; init; } = [];

    public static AdminRoleListResult Unbound(string detail) => new()
    {
        Bound = false,
        Succeeded = false,
        State = "Missing binding",
        Detail = detail,
    };

    public static AdminRoleListResult Failed(string state, string detail) => new()
    {
        Bound = true,
        Succeeded = false,
        State = state,
        Detail = detail,
    };
}

public sealed record AdminAccessOperationResult<T>
{
    public bool Succeeded { get; init; }

    public bool Unsupported { get; init; }

    public string State { get; init; } = string.Empty;

    public string Detail { get; init; } = string.Empty;

    public T? Data { get; init; }

    public static AdminAccessOperationResult<T> Ok(T data, string detail = "Saved.") => new()
    {
        Succeeded = true,
        State = "Updated",
        Detail = detail,
        Data = data,
    };

    public static AdminAccessOperationResult<T> Fail(string state, string detail) => new()
    {
        Succeeded = false,
        Unsupported = false,
        State = state,
        Detail = detail,
    };

    public static AdminAccessOperationResult<T> NotSupported(string detail) => new()
    {
        Succeeded = false,
        Unsupported = true,
        State = "Unsupported",
        Detail = detail,
    };
}

public sealed record AdminAuthorizationOperationInfo(string WireName, string Label, string Description);

public static class AdminAuthorizationOperations
{
    // Canonical AuthorizationOperation wire names from honua-server AuthorizationOperationExtensions.ToWireName().
    public static IReadOnlyList<AdminAuthorizationOperationInfo> All { get; } =
    [
        new("query", "Query / Read", "Read features, tiles, and map images"),
        new("insert", "Insert", "Create new features or records"),
        new("update", "Update", "Modify existing features or attributes"),
        new("delete", "Delete", "Delete features or records"),
        new("export", "Export", "Export layer data to files"),
        new("metadata", "Metadata", "Read service and layer metadata"),
        new("admin", "Admin", "Administrative configuration and management"),
        new("approve", "Approve", "Approve governed operations and releases"),
        new("*", "All operations (*)", "Wildcard permission for every operation"),
    ];

    public static string LabelFor(string wireName)
    {
        if (string.Equals(wireName, "read", StringComparison.OrdinalIgnoreCase))
        {
            return "Query / Read";
        }

        return All.FirstOrDefault(o => string.Equals(o.WireName, wireName, StringComparison.OrdinalIgnoreCase))?.Label
            ?? wireName;
    }
}
