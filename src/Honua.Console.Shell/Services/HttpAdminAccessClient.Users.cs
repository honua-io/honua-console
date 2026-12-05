using System.Net;
using System.Text.Json;
using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

public sealed partial class HttpAdminAccessClient
{
    public async Task<AdminUserListResult> ListUsersAsync(
        AdminUserQuery? query = null,
        CancellationToken cancellationToken = default)
    {
        if (_httpClient is null)
        {
            return AdminUserListResult.Unbound("Connect to a Honua server to manage users.");
        }

        try
        {
            using var response = await _httpClient
                .GetAsync(ResolveUri(BuildListUsersPath(query)), cancellationToken)
                .ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return response.IsSuccessStatusCode
                ? ParseUserListResult(body)
                : AdminUserListResult.Failed(
                    MapStatusState(response.StatusCode),
                    ExtractErrorMessage(body) ?? $"Could not load users (HTTP {(int)response.StatusCode}).");
        }
        catch (Exception ex) when (IsTransient(ex, cancellationToken))
        {
            return AdminUserListResult.Failed(
                "Unavailable",
                "Could not reach the Honua server to load users. Check the connection and try again.");
        }
    }

    public Task<AdminAccessOperationResult<AdminUserSummary>> CreateUserAsync(
        CreateAdminUserRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var payload = new
        {
            username = request.Username.Trim(),
            displayName = string.IsNullOrWhiteSpace(request.DisplayName) ? null : request.DisplayName.Trim(),
            email = string.IsNullOrWhiteSpace(request.Email) ? null : request.Email.Trim(),
            password = request.Password,
            roles = request.Roles.Count > 0 ? request.Roles : ["viewer"],
        };

        return SendMutationAsync(new AdminMutationSpec<AdminUserSummary>
        {
            Method = HttpMethod.Post,
            Path = "/api/v1/admin/users",
            Payload = payload,
            SuccessDetail = $"Created user '{request.Username.Trim()}'.",
            ParseSuccess = ParseUserFromBody,
            UnboundMessage = "Connect to a Honua server to create users.",
            UnsupportedMessage = "Local user creation is not supported by this version of honua-server. Upgrade honua-server or provision users via OIDC/SCIM.",
            TreatNotFoundAsUnsupported = true,
        }, cancellationToken);
    }

    public Task<AdminAccessOperationResult<AdminUserSummary>> UpdateUserRolesAsync(
        string userId,
        IReadOnlyList<string> roles,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ArgumentNullException.ThrowIfNull(roles);

        return SendMutationAsync(new AdminMutationSpec<AdminUserSummary>
        {
            Method = HttpMethod.Put,
            Path = $"/api/v1/admin/users/{Uri.EscapeDataString(userId)}/roles",
            Payload = new { roles },
            SuccessDetail = $"Updated roles for '{userId}'.",
            ParseSuccess = ParseUserFromBody,
            UnboundMessage = "Connect to a Honua server to update user roles.",
            UnsupportedMessage = "Updating user roles is not supported on this server.",
        }, cancellationToken);
    }

    public Task<AdminAccessOperationResult<AdminUserSummary>> ResetUserPasswordAsync(
        string userId,
        string password,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ArgumentException.ThrowIfNullOrWhiteSpace(password);

        return SendMutationAsync(new AdminMutationSpec<AdminUserSummary>
        {
            Method = HttpMethod.Put,
            Path = $"/api/v1/admin/users/{Uri.EscapeDataString(userId)}/password",
            Payload = new { password },
            SuccessDetail = $"Reset password for '{userId}'.",
            ParseSuccess = ParseUserFromBody,
            UnboundMessage = "Connect to a Honua server to reset user passwords.",
            UnsupportedMessage = "Password reset is not supported by this version of honua-server.",
        }, cancellationToken);
    }

    public Task<AdminAccessOperationResult<bool>> DeprovisionUserAsync(
        string userId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);

        return SendMutationAsync(new AdminMutationSpec<bool>
        {
            Method = HttpMethod.Delete,
            Path = $"/api/v1/admin/users/{Uri.EscapeDataString(userId)}",
            SuccessDetail = $"Removed user '{userId}'.",
            ParseSuccess = _ => true,
            UnboundMessage = "Connect to a Honua server to remove users.",
            UnsupportedMessage = "Removing users is not supported on this server.",
            ErrorPrefix = "Could not remove user",
            TransientFailureMessage = "Could not reach the Honua server to remove the user.",
        }, cancellationToken);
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

        try
        {
            var path = $"/api/v1/admin/users/{Uri.EscapeDataString(userId)}/effective-permissions";
            using var response = await _httpClient.GetAsync(ResolveUri(path), cancellationToken).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return MapEffectivePermissionsResponse(userId, response.StatusCode, body);
        }
        catch (Exception ex) when (IsTransient(ex, cancellationToken))
        {
            return AdminAccessOperationResult<AdminEffectivePermissions>.Fail(
                "Unavailable",
                "Could not reach the Honua server to read effective permissions.");
        }
    }

    private static string BuildListUsersPath(AdminUserQuery? query)
    {
        if (query is null) return "/api/v1/admin/users";

        var pairs = new List<string>();
        if (!string.IsNullOrWhiteSpace(query.Source)) pairs.Add($"source={Uri.EscapeDataString(query.Source.Trim())}");
        if (!string.IsNullOrWhiteSpace(query.Role)) pairs.Add($"role={Uri.EscapeDataString(query.Role.Trim())}");
        if (query.IsActive.HasValue) pairs.Add($"isActive={(query.IsActive.Value ? "true" : "false")}");

        return pairs.Count == 0
            ? "/api/v1/admin/users"
            : $"/api/v1/admin/users?{string.Join("&", pairs)}";
    }

    private static AdminUserListResult ParseUserListResult(string body)
    {
        using var doc = JsonDocument.Parse(body);
        var data = UnwrapData(doc.RootElement);
        var users = new List<AdminUserSummary>();
        var total = 0;

        if (data.ValueKind == JsonValueKind.Object)
        {
            if (data.TryGetProperty("users", out var usersElement) && usersElement.ValueKind == JsonValueKind.Array)
            {
                AddParsedUsers(usersElement, users);
            }

            total = ReadInt(data, "totalCount") ?? users.Count;
        }
        else if (data.ValueKind == JsonValueKind.Array)
        {
            AddParsedUsers(data, users);
            total = users.Count;
        }

        return new AdminUserListResult { Bound = true, Succeeded = true, Users = users, TotalCount = total };
    }

    private static void AddParsedUsers(JsonElement array, List<AdminUserSummary> destination)
    {
        foreach (var item in array.EnumerateArray())
        {
            if (ParseUser(item) is { } user) destination.Add(user);
        }
    }

    private static AdminAccessOperationResult<AdminEffectivePermissions> MapEffectivePermissionsResponse(
        string userId,
        HttpStatusCode statusCode,
        string body)
    {
        if (statusCode is HttpStatusCode.NotFound or HttpStatusCode.NotImplemented)
        {
            return AdminAccessOperationResult<AdminEffectivePermissions>.NotSupported(
                ExtractErrorMessage(body) ?? $"Could not load effective permissions (HTTP {(int)statusCode}).");
        }

        if ((int)statusCode is < 200 or >= 300)
        {
            return AdminAccessOperationResult<AdminEffectivePermissions>.Fail(
                MapStatusState(statusCode),
                ExtractErrorMessage(body) ?? $"Could not load effective permissions (HTTP {(int)statusCode}).");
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
}
