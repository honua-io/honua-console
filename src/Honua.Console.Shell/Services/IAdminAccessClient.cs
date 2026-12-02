using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

public interface IAdminAccessClient
{
    Task<AdminUserListResult> ListUsersAsync(
        string? source = null,
        string? role = null,
        bool? isActive = null,
        CancellationToken cancellationToken = default);

    Task<AdminAccessOperationResult<AdminUserSummary>> CreateUserAsync(
        CreateAdminUserRequest request,
        CancellationToken cancellationToken = default);

    Task<AdminAccessOperationResult<AdminUserSummary>> UpdateUserRolesAsync(
        string userId,
        IReadOnlyList<string> roles,
        CancellationToken cancellationToken = default);

    Task<AdminAccessOperationResult<AdminUserSummary>> ResetUserPasswordAsync(
        string userId,
        string password,
        CancellationToken cancellationToken = default);

    Task<AdminAccessOperationResult<bool>> DeprovisionUserAsync(
        string userId,
        CancellationToken cancellationToken = default);

    Task<AdminAccessOperationResult<AdminEffectivePermissions>> GetUserEffectivePermissionsAsync(
        string userId,
        CancellationToken cancellationToken = default);

    Task<AdminRoleListResult> ListRolesAsync(CancellationToken cancellationToken = default);

    Task<AdminAccessOperationResult<AdminRoleSummary>> CreateRoleAsync(
        string name,
        string? description,
        CancellationToken cancellationToken = default);

    Task<AdminAccessOperationResult<AdminRoleSummary>> UpdateRoleAsync(
        Guid roleId,
        string name,
        string? description,
        CancellationToken cancellationToken = default);

    Task<AdminAccessOperationResult<bool>> DeleteRoleAsync(
        Guid roleId,
        CancellationToken cancellationToken = default);

    Task<AdminAccessOperationResult<IReadOnlyList<AdminPermissionGrant>>> GetRolePermissionsAsync(
        Guid roleId,
        CancellationToken cancellationToken = default);

    Task<AdminAccessOperationResult<IReadOnlyList<AdminPermissionGrant>>> SetRolePermissionsAsync(
        Guid roleId,
        IReadOnlyList<AdminPermissionGrant> permissions,
        CancellationToken cancellationToken = default);
}
