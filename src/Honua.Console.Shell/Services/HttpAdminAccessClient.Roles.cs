using System.Text.Json;
using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

public sealed partial class HttpAdminAccessClient
{
    public async Task<AdminRoleListResult> ListRolesAsync(CancellationToken cancellationToken = default)
    {
        if (_httpClient is null)
        {
            return AdminRoleListResult.Unbound("Connect to a Honua server to manage roles.");
        }

        try
        {
            using var response = await _httpClient.GetAsync(ResolveUri("/api/v1/admin/roles"), cancellationToken).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return response.IsSuccessStatusCode
                ? ParseRoleListResult(body)
                : AdminRoleListResult.Failed(
                    MapStatusState(response.StatusCode),
                    ExtractErrorMessage(body) ?? $"Could not load roles (HTTP {(int)response.StatusCode}).");
        }
        catch (Exception ex) when (IsTransient(ex, cancellationToken))
        {
            return AdminRoleListResult.Failed(
                "Unavailable",
                "Could not reach the Honua server to load roles. Check the connection and try again.");
        }
    }

    public Task<AdminAccessOperationResult<AdminRoleSummary>> CreateRoleAsync(
        string name,
        string? description,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        return SendMutationAsync(new AdminMutationSpec<AdminRoleSummary>
        {
            Method = HttpMethod.Post,
            Path = "/api/v1/admin/roles",
            Payload = new { name = name.Trim(), description = NormalizeOptional(description) },
            SuccessDetail = $"Created role '{name.Trim()}'.",
            ParseSuccess = ParseRoleFromBody,
            UnboundMessage = "Connect to a Honua server to create roles.",
            ErrorPrefix = "Server rejected the role change",
        }, cancellationToken);
    }

    public Task<AdminAccessOperationResult<AdminRoleSummary>> UpdateRoleAsync(
        AdminRoleUpdateRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Name);

        return SendMutationAsync(new AdminMutationSpec<AdminRoleSummary>
        {
            Method = HttpMethod.Put,
            Path = $"/api/v1/admin/roles/{request.RoleId:D}",
            Payload = new { name = request.Name.Trim(), description = NormalizeOptional(request.Description) },
            SuccessDetail = $"Updated role '{request.Name.Trim()}'.",
            ParseSuccess = ParseRoleFromBody,
            UnboundMessage = "Connect to a Honua server to update roles.",
            ErrorPrefix = "Server rejected the role change",
        }, cancellationToken);
    }

    public Task<AdminAccessOperationResult<bool>> DeleteRoleAsync(
        Guid roleId,
        CancellationToken cancellationToken = default) =>
        SendMutationAsync(new AdminMutationSpec<bool>
        {
            Method = HttpMethod.Delete,
            Path = $"/api/v1/admin/roles/{roleId:D}",
            SuccessDetail = "Role deleted.",
            ParseSuccess = _ => true,
            UnboundMessage = "Connect to a Honua server to delete roles.",
            ErrorPrefix = "Could not delete role",
            TransientFailureMessage = "Could not reach the Honua server to delete the role.",
        }, cancellationToken);

    public async Task<AdminAccessOperationResult<IReadOnlyList<AdminPermissionGrant>>> GetRolePermissionsAsync(
        Guid roleId,
        CancellationToken cancellationToken = default)
    {
        if (_httpClient is null)
        {
            return AdminAccessOperationResult<IReadOnlyList<AdminPermissionGrant>>.Fail(
                "Missing binding",
                "Connect to a Honua server to load role permissions.");
        }

        try
        {
            var uri = ResolveUri($"/api/v1/admin/roles/{roleId:D}/permissions");
            using var response = await _httpClient.GetAsync(uri, cancellationToken).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return AdminAccessOperationResult<IReadOnlyList<AdminPermissionGrant>>.Fail(
                    MapStatusState(response.StatusCode),
                    ExtractErrorMessage(body) ?? $"Could not load role permissions (HTTP {(int)response.StatusCode}).");
            }

            return AdminAccessOperationResult<IReadOnlyList<AdminPermissionGrant>>.Ok(
                ParseGrantsFromBody(body) ?? [],
                "Loaded role permissions.");
        }
        catch (Exception ex) when (IsTransient(ex, cancellationToken))
        {
            return AdminAccessOperationResult<IReadOnlyList<AdminPermissionGrant>>.Fail(
                "Unavailable",
                "Could not reach the Honua server to load role permissions.");
        }
    }

    public Task<AdminAccessOperationResult<IReadOnlyList<AdminPermissionGrant>>> SetRolePermissionsAsync(
        Guid roleId,
        IReadOnlyList<AdminPermissionGrant> permissions,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(permissions);

        var payload = new
        {
            permissions = permissions.Select(p => new
            {
                service = p.Service,
                layer = p.Layer,
                operation = p.Operation,
            }).ToArray(),
        };

        return SendMutationAsync(new AdminMutationSpec<IReadOnlyList<AdminPermissionGrant>>
        {
            Method = HttpMethod.Put,
            Path = $"/api/v1/admin/roles/{roleId:D}/permissions",
            Payload = payload,
            SuccessDetail = "Saved role permissions.",
            ParseSuccess = body => ParseGrantsFromBody(body) ?? permissions,
            UnboundMessage = "Connect to a Honua server to update role permissions.",
            ErrorPrefix = "Could not save role permissions",
            TransientFailureMessage = "Could not reach the Honua server to save role permissions.",
        }, cancellationToken);
    }

    private static AdminRoleListResult ParseRoleListResult(string body)
    {
        using var doc = JsonDocument.Parse(body);
        var data = UnwrapData(doc.RootElement);
        var roles = new List<AdminRoleSummary>();
        if (data.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in data.EnumerateArray())
            {
                if (ParseRole(item) is { } role) roles.Add(role);
            }
        }

        return new AdminRoleListResult { Bound = true, Succeeded = true, Roles = roles };
    }

    private static AdminUserSummary? ParseUserFromBody(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return null;
        using var doc = JsonDocument.Parse(body);
        return ParseUser(UnwrapData(doc.RootElement));
    }

    private static AdminRoleSummary? ParseRoleFromBody(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return null;
        using var doc = JsonDocument.Parse(body);
        return ParseRole(UnwrapData(doc.RootElement));
    }

    private static IReadOnlyList<AdminPermissionGrant>? ParseGrantsFromBody(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return null;
        try
        {
            using var doc = JsonDocument.Parse(body);
            var data = UnwrapData(doc.RootElement);
            return data.ValueKind == JsonValueKind.Array
                ? ParseGrantsArray(data)
                : ParseGrants(data, "permissions");
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static JsonElement UnwrapData(JsonElement root) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty("data", out var data)
            ? data
            : root;

    private static AdminUserSummary? ParseUser(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object) return null;
        var userId = ReadString(element, "userId");
        if (string.IsNullOrWhiteSpace(userId)) return null;

        Guid? providerId = Guid.TryParse(ReadString(element, "providerId"), out var parsed) ? parsed : null;
        return new AdminUserSummary
        {
            UserId = userId,
            DisplayName = ReadString(element, "displayName") ?? userId,
            Email = ReadString(element, "email"),
            ProvisioningSource = ReadString(element, "provisioningSource") ?? "local",
            ProviderId = providerId,
            IsActive = ReadBool(element, "isActive") ?? true,
            Roles = ReadStringArray(element, "roles"),
            CreatedAt = ReadDateTimeOffset(element, "createdAt") ?? DateTimeOffset.MinValue,
            UpdatedAt = ReadDateTimeOffset(element, "updatedAt") ?? DateTimeOffset.MinValue,
        };
    }

    private static AdminRoleSummary? ParseRole(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object) return null;
        var rawId = ReadString(element, "roleId") ?? ReadString(element, "id");
        if (!Guid.TryParse(rawId, out var roleId)) return null;
        var name = ReadString(element, "name");
        if (string.IsNullOrWhiteSpace(name)) return null;

        return new AdminRoleSummary
        {
            RoleId = roleId,
            Name = name,
            Description = ReadString(element, "description"),
            IsBuiltIn = ReadBool(element, "isBuiltIn") ?? false,
            Permissions = ParseGrants(element, "permissions"),
            CreatedAt = ReadDateTimeOffset(element, "createdAt") ?? DateTimeOffset.MinValue,
            UpdatedAt = ReadDateTimeOffset(element, "updatedAt") ?? DateTimeOffset.MinValue,
        };
    }

    private static IReadOnlyList<AdminPermissionGrant> ParseGrants(JsonElement element, string propertyName) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(propertyName, out var prop)
        && prop.ValueKind == JsonValueKind.Array
            ? ParseGrantsArray(prop)
            : [];

    private static IReadOnlyList<AdminPermissionGrant> ParseGrantsArray(JsonElement array)
    {
        var result = new List<AdminPermissionGrant>();
        foreach (var item in array.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            result.Add(new AdminPermissionGrant
            {
                Service = ReadString(item, "service") ?? "*",
                Layer = ReadString(item, "layer") ?? "*",
                Operation = ReadString(item, "operation") ?? "*",
            });
        }

        return result;
    }

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? ReadString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;

    private static int? ReadInt(JsonElement element, string name) =>
        element.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out var val)
            ? val
            : null;

    private static bool? ReadBool(JsonElement element, string name) =>
        element.TryGetProperty(name, out var prop) && prop.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? prop.GetBoolean()
            : null;

    private static DateTimeOffset? ReadDateTimeOffset(JsonElement element, string name) =>
        element.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String && prop.TryGetDateTimeOffset(out var dt)
            ? dt
            : null;

    private static IReadOnlyList<string> ReadStringArray(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var prop) || prop.ValueKind != JsonValueKind.Array) return [];
        var list = new List<string>();
        foreach (var item in prop.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString()))
            {
                list.Add(item.GetString()!);
            }
        }

        return list;
    }
}
