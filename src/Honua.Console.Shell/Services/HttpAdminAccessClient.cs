using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Services;

public sealed class HttpAdminAccessClient : IAdminAccessClient, IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly HttpClient? _httpClient;
    private readonly bool _ownsHttpClient;

    public HttpAdminAccessClient(HttpClient httpClient)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
    }

    [ActivatorUtilitiesConstructor]
    public HttpAdminAccessClient(IHonuaAdminOperateClient client, IServiceProvider serviceProvider)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(serviceProvider);

        if (serviceProvider.GetService<IHonuaServerBoundClientFactory>() is not null
            || (serviceProvider.GetService<IConsoleEnvironmentProfileStore>() is not null
                && serviceProvider.GetService<IConsoleAccountSessionStore>() is not null))
        {
            _httpClient = HonuaServerClientFactory.Create(serviceProvider, client.BaseUri);
            _ownsHttpClient = true;
        }
    }

    public async Task<AdminUserListResult> ListUsersAsync(
        string? source = null,
        string? role = null,
        bool? isActive = null,
        CancellationToken cancellationToken = default)
    {
        if (_httpClient is null)
        {
            return AdminUserListResult.Unbound("Connect to a Honua server to manage users.");
        }

        var query = new List<string>();
        if (!string.IsNullOrWhiteSpace(source)) query.Add($"source={Uri.EscapeDataString(source.Trim())}");
        if (!string.IsNullOrWhiteSpace(role)) query.Add($"role={Uri.EscapeDataString(role.Trim())}");
        if (isActive.HasValue) query.Add($"isActive={(isActive.Value ? "true" : "false")}");

        var path = query.Count == 0
            ? "/api/v1/admin/users"
            : $"/api/v1/admin/users?{string.Join("&", query)}";

        try
        {
            using var response = await _httpClient.GetAsync(path, cancellationToken).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return AdminUserListResult.Failed(
                    MapStatusState(response.StatusCode),
                    ExtractErrorMessage(body) ?? $"Could not load users (HTTP {(int)response.StatusCode}).");
            }

            using var doc = JsonDocument.Parse(body);
            var data = UnwrapData(doc.RootElement);
            var users = new List<AdminUserSummary>();
            var total = 0;

            if (data.ValueKind == JsonValueKind.Object)
            {
                if (data.TryGetProperty("users", out var usersElement) && usersElement.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in usersElement.EnumerateArray())
                    {
                        if (ParseUser(item) is { } user) users.Add(user);
                    }
                }

                total = ReadInt(data, "totalCount") ?? users.Count;
            }
            else if (data.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in data.EnumerateArray())
                {
                    if (ParseUser(item) is { } user) users.Add(user);
                }
                total = users.Count;
            }

            return new AdminUserListResult
            {
                Bound = true,
                Succeeded = true,
                Users = users,
                TotalCount = total,
            };
        }
        catch (Exception ex) when (IsTransient(ex, cancellationToken))
        {
            return AdminUserListResult.Failed(
                "Unavailable",
                "Could not reach the Honua server to load users. Check the connection and try again.");
        }
    }

    public async Task<AdminAccessOperationResult<AdminUserSummary>> CreateUserAsync(
        CreateAdminUserRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (_httpClient is null)
        {
            return AdminAccessOperationResult<AdminUserSummary>.Fail(
                "Missing binding",
                "Connect to a Honua server to create users.");
        }

        var payload = new
        {
            username = request.Username.Trim(),
            displayName = string.IsNullOrWhiteSpace(request.DisplayName) ? null : request.DisplayName.Trim(),
            email = string.IsNullOrWhiteSpace(request.Email) ? null : request.Email.Trim(),
            password = request.Password,
            roles = request.Roles.Count > 0 ? request.Roles : ["viewer"],
        };

        return await SendUserMutationAsync(
            HttpMethod.Post,
            "/api/v1/admin/users",
            payload,
            $"Created user '{request.Username.Trim()}'.",
            unsupportedMessage: "Local user creation is not supported by this version of honua-server. Upgrade honua-server or provision users via OIDC/SCIM.",
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<AdminAccessOperationResult<AdminUserSummary>> UpdateUserRolesAsync(
        string userId,
        IReadOnlyList<string> roles,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ArgumentNullException.ThrowIfNull(roles);
        if (_httpClient is null)
        {
            return AdminAccessOperationResult<AdminUserSummary>.Fail(
                "Missing binding",
                "Connect to a Honua server to update user roles.");
        }

        var path = $"/api/v1/admin/users/{Uri.EscapeDataString(userId)}/roles";
        return await SendUserMutationAsync(
            HttpMethod.Put,
            path,
            new { roles },
            $"Updated roles for '{userId}'.",
            unsupportedMessage: "Updating user roles is not supported on this server.",
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<AdminAccessOperationResult<AdminUserSummary>> ResetUserPasswordAsync(
        string userId,
        string password,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ArgumentException.ThrowIfNullOrWhiteSpace(password);
        if (_httpClient is null)
        {
            return AdminAccessOperationResult<AdminUserSummary>.Fail(
                "Missing binding",
                "Connect to a Honua server to reset user passwords.");
        }

        var path = $"/api/v1/admin/users/{Uri.EscapeDataString(userId)}/password";
        return await SendUserMutationAsync(
            HttpMethod.Put,
            path,
            new { password },
            $"Reset password for '{userId}'.",
            unsupportedMessage: "Password reset is not supported by this version of honua-server.",
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<AdminAccessOperationResult<bool>> DeprovisionUserAsync(
        string userId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        if (_httpClient is null)
        {
            return AdminAccessOperationResult<bool>.Fail("Missing binding", "Connect to a Honua server to remove users.");
        }

        var path = $"/api/v1/admin/users/{Uri.EscapeDataString(userId)}";
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Delete, path);
            using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (ConsoleWriteOutcome.IsUnverified(request))
            {
                return AdminAccessOperationResult<bool>.Fail(ConsoleWriteOutcome.UnverifiedState, ConsoleWriteOutcome.UnverifiedDetail);
            }

            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                return AdminAccessOperationResult<bool>.Ok(true, $"Removed user '{userId}'.");
            }

            return AdminAccessOperationResult<bool>.Fail(
                MapStatusState(response.StatusCode),
                ExtractErrorMessage(body) ?? $"Could not remove user (HTTP {(int)response.StatusCode}).",
                unsupported: response.StatusCode is HttpStatusCode.MethodNotAllowed or HttpStatusCode.NotImplemented);
        }
        catch (Exception ex) when (IsTransient(ex, cancellationToken))
        {
            return AdminAccessOperationResult<bool>.Fail(
                "Unavailable",
                "Could not reach the Honua server to remove the user.");
        }
    }

    public async Task<AdminAccessOperationResult<AdminEffectivePermissions>> GetUserEffectivePermissionsAsync(
        string userId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        if (_httpClient is null)
        {
            return AdminAccessOperationResult<AdminEffectivePermissions>.Fail(
                "Missing binding",
                "Connect to a Honua server to inspect effective permissions.");
        }

        var path = $"/api/v1/admin/users/{Uri.EscapeDataString(userId)}/effective-permissions";
        try
        {
            using var response = await _httpClient.GetAsync(path, cancellationToken).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return AdminAccessOperationResult<AdminEffectivePermissions>.Fail(
                    MapStatusState(response.StatusCode),
                    ExtractErrorMessage(body) ?? $"Could not load effective permissions (HTTP {(int)response.StatusCode}).",
                    unsupported: response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.NotImplemented);
            }

            using var doc = JsonDocument.Parse(body);
            var data = UnwrapData(doc.RootElement);
            var effective = new AdminEffectivePermissions
            {
                UserId = ReadString(data, "userId") ?? userId,
                Roles = ReadStringArray(data, "roles"),
                Permissions = ParseGrants(data, "permissions"),
                ResolvedAt = ReadDateTimeOffset(data, "resolvedAt") ?? DateTimeOffset.UtcNow,
            };

            return AdminAccessOperationResult<AdminEffectivePermissions>.Ok(effective, "Loaded effective permissions.");
        }
        catch (Exception ex) when (IsTransient(ex, cancellationToken))
        {
            return AdminAccessOperationResult<AdminEffectivePermissions>.Fail(
                "Unavailable",
                "Could not reach the Honua server to read effective permissions.");
        }
    }

    public async Task<AdminRoleListResult> ListRolesAsync(CancellationToken cancellationToken = default)
    {
        if (_httpClient is null)
        {
            return AdminRoleListResult.Unbound("Connect to a Honua server to manage roles.");
        }

        try
        {
            using var response = await _httpClient.GetAsync("/api/v1/admin/roles", cancellationToken).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return AdminRoleListResult.Failed(
                    MapStatusState(response.StatusCode),
                    ExtractErrorMessage(body) ?? $"Could not load roles (HTTP {(int)response.StatusCode}).");
            }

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

            return new AdminRoleListResult
            {
                Bound = true,
                Succeeded = true,
                Roles = roles,
            };
        }
        catch (Exception ex) when (IsTransient(ex, cancellationToken))
        {
            return AdminRoleListResult.Failed(
                "Unavailable",
                "Could not reach the Honua server to load roles. Check the connection and try again.");
        }
    }

    public async Task<AdminAccessOperationResult<AdminRoleSummary>> CreateRoleAsync(
        string name,
        string? description,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (_httpClient is null)
        {
            return AdminAccessOperationResult<AdminRoleSummary>.Fail("Missing binding", "Connect to a Honua server to create roles.");
        }

        return await SendRoleMutationAsync(
            HttpMethod.Post,
            "/api/v1/admin/roles",
            new { name = name.Trim(), description = string.IsNullOrWhiteSpace(description) ? null : description.Trim() },
            $"Created role '{name.Trim()}'.",
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<AdminAccessOperationResult<AdminRoleSummary>> UpdateRoleAsync(
        Guid roleId,
        string name,
        string? description,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (_httpClient is null)
        {
            return AdminAccessOperationResult<AdminRoleSummary>.Fail("Missing binding", "Connect to a Honua server to update roles.");
        }

        return await SendRoleMutationAsync(
            HttpMethod.Put,
            $"/api/v1/admin/roles/{roleId:D}",
            new { name = name.Trim(), description = string.IsNullOrWhiteSpace(description) ? null : description.Trim() },
            $"Updated role '{name.Trim()}'.",
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<AdminAccessOperationResult<bool>> DeleteRoleAsync(
        Guid roleId,
        CancellationToken cancellationToken = default)
    {
        if (_httpClient is null)
        {
            return AdminAccessOperationResult<bool>.Fail("Missing binding", "Connect to a Honua server to delete roles.");
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Delete, $"/api/v1/admin/roles/{roleId:D}");
            using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (ConsoleWriteOutcome.IsUnverified(request))
            {
                return AdminAccessOperationResult<bool>.Fail(ConsoleWriteOutcome.UnverifiedState, ConsoleWriteOutcome.UnverifiedDetail);
            }

            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                return AdminAccessOperationResult<bool>.Ok(true, "Role deleted.");
            }

            return AdminAccessOperationResult<bool>.Fail(
                MapStatusState(response.StatusCode),
                ExtractErrorMessage(body) ?? $"Could not delete role (HTTP {(int)response.StatusCode}).");
        }
        catch (Exception ex) when (IsTransient(ex, cancellationToken))
        {
            return AdminAccessOperationResult<bool>.Fail("Unavailable", "Could not reach the Honua server to delete the role.");
        }
    }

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
            using var response = await _httpClient.GetAsync($"/api/v1/admin/roles/{roleId:D}/permissions", cancellationToken).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return AdminAccessOperationResult<IReadOnlyList<AdminPermissionGrant>>.Fail(
                    MapStatusState(response.StatusCode),
                    ExtractErrorMessage(body) ?? $"Could not load role permissions (HTTP {(int)response.StatusCode}).");
            }

            using var doc = JsonDocument.Parse(body);
            var data = UnwrapData(doc.RootElement);
            var grants = data.ValueKind == JsonValueKind.Array
                ? ParseGrantsArray(data)
                : ParseGrants(data, "permissions");

            return AdminAccessOperationResult<IReadOnlyList<AdminPermissionGrant>>.Ok(grants, "Loaded role permissions.");
        }
        catch (Exception ex) when (IsTransient(ex, cancellationToken))
        {
            return AdminAccessOperationResult<IReadOnlyList<AdminPermissionGrant>>.Fail(
                "Unavailable",
                "Could not reach the Honua server to load role permissions.");
        }
    }

    public async Task<AdminAccessOperationResult<IReadOnlyList<AdminPermissionGrant>>> SetRolePermissionsAsync(
        Guid roleId,
        IReadOnlyList<AdminPermissionGrant> permissions,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        if (_httpClient is null)
        {
            return AdminAccessOperationResult<IReadOnlyList<AdminPermissionGrant>>.Fail(
                "Missing binding",
                "Connect to a Honua server to update role permissions.");
        }

        var payload = new
        {
            permissions = permissions.Select(p => new
            {
                service = p.Service,
                layer = p.Layer,
                operation = p.Operation,
            }).ToArray(),
        };

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/admin/roles/{roleId:D}/permissions")
            {
                Content = JsonContent.Create(payload, options: JsonOptions),
            };
            using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (ConsoleWriteOutcome.IsUnverified(request))
            {
                return AdminAccessOperationResult<IReadOnlyList<AdminPermissionGrant>>.Fail(
                    ConsoleWriteOutcome.UnverifiedState,
                    ConsoleWriteOutcome.UnverifiedDetail);
            }

            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return AdminAccessOperationResult<IReadOnlyList<AdminPermissionGrant>>.Fail(
                    MapStatusState(response.StatusCode),
                    ExtractErrorMessage(body) ?? $"Could not save role permissions (HTTP {(int)response.StatusCode}).");
            }

            IReadOnlyList<AdminPermissionGrant> saved = permissions;
            if (!string.IsNullOrWhiteSpace(body))
            {
                try
                {
                    using var doc = JsonDocument.Parse(body);
                    var data = UnwrapData(doc.RootElement);
                    saved = data.ValueKind == JsonValueKind.Array
                        ? ParseGrantsArray(data)
                        : ParseGrants(data, "permissions");
                }
                catch (JsonException)
                {
                }
            }

            return AdminAccessOperationResult<IReadOnlyList<AdminPermissionGrant>>.Ok(saved, "Saved role permissions.");
        }
        catch (Exception ex) when (IsTransient(ex, cancellationToken))
        {
            return AdminAccessOperationResult<IReadOnlyList<AdminPermissionGrant>>.Fail(
                "Unavailable",
                "Could not reach the Honua server to save role permissions.");
        }
    }

    public void Dispose()
    {
        if (_ownsHttpClient)
        {
            _httpClient?.Dispose();
        }
    }

    private async Task<AdminAccessOperationResult<AdminUserSummary>> SendUserMutationAsync(
        HttpMethod method,
        string path,
        object payload,
        string successDetail,
        string unsupportedMessage,
        CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(method, path)
            {
                Content = JsonContent.Create(payload, options: JsonOptions),
            };
            using var response = await _httpClient!.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (ConsoleWriteOutcome.IsUnverified(request))
            {
                return AdminAccessOperationResult<AdminUserSummary>.Fail(
                    ConsoleWriteOutcome.UnverifiedState,
                    ConsoleWriteOutcome.UnverifiedDetail);
            }

            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (response.StatusCode is HttpStatusCode.MethodNotAllowed or HttpStatusCode.NotImplemented
                || (response.StatusCode == HttpStatusCode.NotFound && method == HttpMethod.Post))
            {
                return AdminAccessOperationResult<AdminUserSummary>.Fail("Unsupported", unsupportedMessage, unsupported: true);
            }

            if (!response.IsSuccessStatusCode)
            {
                return AdminAccessOperationResult<AdminUserSummary>.Fail(
                    MapStatusState(response.StatusCode),
                    ExtractErrorMessage(body) ?? $"Server rejected the request (HTTP {(int)response.StatusCode}).");
            }

            AdminUserSummary? parsed = null;
            if (!string.IsNullOrWhiteSpace(body))
            {
                using var doc = JsonDocument.Parse(body);
                parsed = ParseUser(UnwrapData(doc.RootElement));
            }

            return new AdminAccessOperationResult<AdminUserSummary>
            {
                Succeeded = true,
                State = "Updated",
                Detail = successDetail,
                Data = parsed,
            };
        }
        catch (Exception ex) when (IsTransient(ex, cancellationToken))
        {
            return AdminAccessOperationResult<AdminUserSummary>.Fail(
                "Unavailable",
                "Could not reach the Honua server. Check the connection and try again.");
        }
    }

    private async Task<AdminAccessOperationResult<AdminRoleSummary>> SendRoleMutationAsync(
        HttpMethod method,
        string path,
        object payload,
        string successDetail,
        CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(method, path)
            {
                Content = JsonContent.Create(payload, options: JsonOptions),
            };
            using var response = await _httpClient!.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (ConsoleWriteOutcome.IsUnverified(request))
            {
                return AdminAccessOperationResult<AdminRoleSummary>.Fail(
                    ConsoleWriteOutcome.UnverifiedState,
                    ConsoleWriteOutcome.UnverifiedDetail);
            }

            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return AdminAccessOperationResult<AdminRoleSummary>.Fail(
                    MapStatusState(response.StatusCode),
                    ExtractErrorMessage(body) ?? $"Server rejected the role change (HTTP {(int)response.StatusCode}).");
            }

            AdminRoleSummary? parsed = null;
            if (!string.IsNullOrWhiteSpace(body))
            {
                using var doc = JsonDocument.Parse(body);
                parsed = ParseRole(UnwrapData(doc.RootElement));
            }

            return new AdminAccessOperationResult<AdminRoleSummary>
            {
                Succeeded = true,
                State = "Updated",
                Detail = successDetail,
                Data = parsed,
            };
        }
        catch (Exception ex) when (IsTransient(ex, cancellationToken))
        {
            return AdminAccessOperationResult<AdminRoleSummary>.Fail(
                "Unavailable",
                "Could not reach the Honua server. Check the connection and try again.");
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

        Guid? providerId = null;
        var rawProviderId = ReadString(element, "providerId");
        if (Guid.TryParse(rawProviderId, out var parsedProvider)) providerId = parsedProvider;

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

    private static IReadOnlyList<AdminPermissionGrant> ParseGrants(JsonElement element, string propertyName)
    {
        if (element.ValueKind != JsonValueKind.Object
            || !element.TryGetProperty(propertyName, out var prop)
            || prop.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return ParseGrantsArray(prop);
    }

    private static IReadOnlyList<AdminPermissionGrant> ParseGrantsArray(JsonElement array)
    {
        var result = new List<AdminPermissionGrant>();
        foreach (var item in array.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            var service = ReadString(item, "service") ?? "*";
            var layer = ReadString(item, "layer") ?? "*";
            var operation = ReadString(item, "operation") ?? "*";
            result.Add(new AdminPermissionGrant
            {
                Service = service,
                Layer = layer,
                Operation = operation,
            });
        }
        return result;
    }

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
        if (!element.TryGetProperty(name, out var prop) || prop.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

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

    private static string MapStatusState(HttpStatusCode status) => status switch
    {
        HttpStatusCode.Unauthorized => "Unauthorized",
        HttpStatusCode.Forbidden => "Forbidden",
        HttpStatusCode.Conflict => "Conflict",
        HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity => "Rejected",
        HttpStatusCode.NotFound => "Not found",
        HttpStatusCode.MethodNotAllowed or HttpStatusCode.NotImplemented => "Unsupported",
        _ => "Unavailable",
    };

    private static string? ExtractErrorMessage(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return null;
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
            foreach (var key in new[] { "detail", "message", "title" })
            {
                if (doc.RootElement.TryGetProperty(key, out var prop)
                    && prop.ValueKind == JsonValueKind.String
                    && !string.IsNullOrWhiteSpace(prop.GetString()))
                {
                    return prop.GetString();
                }
            }
        }
        catch (JsonException)
        {
        }
        return null;
    }

    private static bool IsTransient(Exception ex, CancellationToken cancellationToken) =>
        ex is HttpRequestException or JsonException or IOException
        || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested);
}
