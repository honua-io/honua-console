using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

public sealed class UnsupportedAdminAccessClient : IAdminAccessClient
{
    private const string BindingDetail =
        "Configure Honua:Server:BaseUrl or HONUA_SERVER_BASE_URL to manage users and roles on honua-server.";

    public Task<AdminUserListResult> ListUsersAsync(
        string? source = null,
        string? role = null,
        bool? isActive = null,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(AdminUserListResult.Unbound(BindingDetail));

    public Task<AdminAccessOperationResult<AdminUserSummary>> CreateUserAsync(
        CreateAdminUserRequest request,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(AdminAccessOperationResult<AdminUserSummary>.Fail("Missing binding", BindingDetail));

    public Task<AdminAccessOperationResult<AdminUserSummary>> UpdateUserRolesAsync(
        string userId,
        IReadOnlyList<string> roles,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(AdminAccessOperationResult<AdminUserSummary>.Fail("Missing binding", BindingDetail));

    public Task<AdminAccessOperationResult<AdminUserSummary>> ResetUserPasswordAsync(
        string userId,
        string password,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(AdminAccessOperationResult<AdminUserSummary>.Fail("Missing binding", BindingDetail));

    public Task<AdminAccessOperationResult<bool>> DeprovisionUserAsync(
        string userId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(AdminAccessOperationResult<bool>.Fail("Missing binding", BindingDetail));

    public Task<AdminAccessOperationResult<AdminEffectivePermissions>> GetUserEffectivePermissionsAsync(
        string userId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(AdminAccessOperationResult<AdminEffectivePermissions>.Fail("Missing binding", BindingDetail));

    public Task<AdminRoleListResult> ListRolesAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(AdminRoleListResult.Unbound(BindingDetail));

    public Task<AdminAccessOperationResult<AdminRoleSummary>> CreateRoleAsync(
        string name,
        string? description,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(AdminAccessOperationResult<AdminRoleSummary>.Fail("Missing binding", BindingDetail));

    public Task<AdminAccessOperationResult<AdminRoleSummary>> UpdateRoleAsync(
        Guid roleId,
        string name,
        string? description,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(AdminAccessOperationResult<AdminRoleSummary>.Fail("Missing binding", BindingDetail));

    public Task<AdminAccessOperationResult<bool>> DeleteRoleAsync(
        Guid roleId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(AdminAccessOperationResult<bool>.Fail("Missing binding", BindingDetail));

    public Task<AdminAccessOperationResult<IReadOnlyList<AdminPermissionGrant>>> GetRolePermissionsAsync(
        Guid roleId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(AdminAccessOperationResult<IReadOnlyList<AdminPermissionGrant>>.Fail("Missing binding", BindingDetail));

    public Task<AdminAccessOperationResult<IReadOnlyList<AdminPermissionGrant>>> SetRolePermissionsAsync(
        Guid roleId,
        IReadOnlyList<AdminPermissionGrant> permissions,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(AdminAccessOperationResult<IReadOnlyList<AdminPermissionGrant>>.Fail("Missing binding", BindingDetail));
}
