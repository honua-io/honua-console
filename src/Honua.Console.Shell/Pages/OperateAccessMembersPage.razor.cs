using System.Globalization;
using Honua.Console.Contracts;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Pages;

public partial class OperateAccessMembersPage
{
    [Inject]
    private NavigationManager Navigation { get; set; } = default!;

    [SupplyParameterFromQuery(Name = "environment")]
    private string? Environment { get; set; }

    private IAdminAccessClient? AdminAccess => Services.GetService<IAdminAccessClient>();

    private bool _loading = true;
    private bool _bound;
    private bool _retiredEnvironmentLink;
    private bool _busy;
    private string? _loadError;
    private string? _loadErrorState;
    private string? _statusBanner;
    private bool _statusBannerError;

    private IReadOnlyList<AdminUserSummary> _users = [];
    private IReadOnlyList<AdminRoleSummary> _roles = [];

    private string _searchQuery = string.Empty;
    private string _statusFilter = "all";
    private string _roleFilter = string.Empty;
    private string _sourceFilter = string.Empty;

    private bool _createModalOpen;
    private string _newUsername = string.Empty;
    private string _newDisplayName = string.Empty;
    private string _newEmail = string.Empty;
    private string _newPassword = string.Empty;
    private readonly HashSet<string> _newUserRoles = new(StringComparer.OrdinalIgnoreCase);

    private AdminUserSummary? _editRolesTarget;
    private readonly HashSet<string> _editUserRoles = new(StringComparer.OrdinalIgnoreCase);

    private AdminUserSummary? _resetPasswordTarget;
    private string _resetPassword = string.Empty;
    private string _resetPasswordConfirm = string.Empty;

    private AdminUserSummary? _permissionsTarget;
    private bool _loadingPermissions;
    private AdminEffectivePermissions? _effectivePermissions;

    private string? _modalError;
    private ConsoleConfirmDialog? _confirm;
    private string? _loadedEnvironmentKey;
    private int _generation;
    private bool _disposed;

    private int ActiveUserCount => _users.Count(u => u.IsActive);
    private int InactiveUserCount => _users.Count(u => !u.IsActive);

    private bool HasActiveFilters =>
        !string.IsNullOrWhiteSpace(_searchQuery)
        || !string.Equals(_statusFilter, "all", StringComparison.OrdinalIgnoreCase)
        || !string.IsNullOrWhiteSpace(_roleFilter)
        || !string.IsNullOrWhiteSpace(_sourceFilter);

    private IReadOnlyList<string> AssignableRoleNames
    {
        get
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var role in _roles) names.Add(role.Name);
            foreach (var user in _users)
            {
                foreach (var role in user.Roles) names.Add(role);
            }

            if (names.Count == 0)
            {
                names.Add("viewer");
                names.Add("admin");
            }

            return names.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
        }
    }

    private IReadOnlyList<string> FilterRoleNames => AssignableRoleNames;

    private IReadOnlyList<string> FilterSourceNames =>
        _users.Select(u => u.ProvisioningSource)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(s => s, StringComparer.OrdinalIgnoreCase)
            .ToArray();

    private IReadOnlyList<AdminUserSummary> FilteredUsers =>
        _users.Where(MatchesFilters).ToArray();

    private bool IsCurrent(int generation) => !_disposed && generation == _generation;

    private string AccessHref(string path) => Navigation.ToConsoleHref(
        string.IsNullOrWhiteSpace(Environment)
            ? "/" + path.TrimStart('/')
            : "/" + path.TrimStart('/') + $"?environment={Uri.EscapeDataString(Environment!)}");

    protected override async Task OnParametersSetAsync()
    {
        if (ConsoleRetiredEnvironmentQuery.HasRetiredKey(Navigation.Uri))
        {
            _retiredEnvironmentLink = true;
            _loading = false;
            _users = [];
            _roles = [];
            CloseModals();
            _generation++;
            return;
        }

        _retiredEnvironmentLink = false;
        var key = Environment ?? "current";
        if (string.Equals(_loadedEnvironmentKey, key, StringComparison.Ordinal)) return;
        _loadedEnvironmentKey = key;
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        var generation = ++_generation;
        _loading = true;
        _loadError = null;
        _loadErrorState = null;
        CloseModals();

        var client = AdminAccess;
        if (client is null)
        {
            ApplyUnboundState();
            return;
        }

        var usersTask = client.ListUsersAsync();
        var rolesTask = client.ListRolesAsync();
        await Task.WhenAll(usersTask, rolesTask);

        if (!IsCurrent(generation)) return;
        ApplyLoadedAccess(usersTask.Result, rolesTask.Result);
    }

    private void ApplyUnboundState()
    {
        _bound = false;
        _loadErrorState = "Missing binding";
        _loadError = "Configure Honua:Server:BaseUrl or HONUA_SERVER_BASE_URL to manage users on honua-server.";
        _loading = false;
    }

    private void ApplyLoadedAccess(AdminUserListResult usersResult, AdminRoleListResult rolesResult)
    {
        _bound = usersResult.Bound;
        if (!usersResult.Succeeded)
        {
            _loadErrorState = usersResult.State ?? "Unavailable";
            _loadError = usersResult.Detail ?? "Could not load users from honua-server.";
            _users = [];
        }
        else
        {
            _users = usersResult.Users;
        }

        _roles = rolesResult.Succeeded ? rolesResult.Roles : [];
        _loading = false;
    }

    private bool MatchesFilters(AdminUserSummary user)
    {
        if (string.Equals(_statusFilter, "active", StringComparison.OrdinalIgnoreCase) && !user.IsActive) return false;
        if (string.Equals(_statusFilter, "inactive", StringComparison.OrdinalIgnoreCase) && user.IsActive) return false;
        if (!string.IsNullOrWhiteSpace(_roleFilter)
            && !user.Roles.Contains(_roleFilter, StringComparer.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(_sourceFilter)
            && !string.Equals(user.ProvisioningSource, _sourceFilter, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(_searchQuery))
        {
            var q = _searchQuery.Trim();
            var match = user.UserId.Contains(q, StringComparison.OrdinalIgnoreCase)
                || user.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase)
                || (user.Email?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false);
            if (!match) return false;
        }

        return true;
    }

    private void ClearFilters()
    {
        _searchQuery = string.Empty;
        _statusFilter = "all";
        _roleFilter = string.Empty;
        _sourceFilter = string.Empty;
    }

    private void OpenCreateModal()
    {
        CloseModals();
        _newUsername = string.Empty;
        _newDisplayName = string.Empty;
        _newEmail = string.Empty;
        _newPassword = string.Empty;
        _newUserRoles.Clear();
        if (AssignableRoleNames.Contains("viewer", StringComparer.OrdinalIgnoreCase))
        {
            _newUserRoles.Add("viewer");
        }
        else if (AssignableRoleNames.Count > 0)
        {
            _newUserRoles.Add(AssignableRoleNames[0]);
        }

        _createModalOpen = true;
    }

    private void OpenEditRolesModal(AdminUserSummary user)
    {
        CloseModals();
        _editRolesTarget = user;
        _editUserRoles.Clear();
        foreach (var role in user.Roles)
        {
            _editUserRoles.Add(role);
        }
    }

    private void OpenResetPasswordModal(AdminUserSummary user)
    {
        CloseModals();
        _resetPasswordTarget = user;
        _resetPassword = string.Empty;
        _resetPasswordConfirm = string.Empty;
    }

    private async Task OpenEffectivePermissionsAsync(AdminUserSummary user)
    {
        CloseModals();
        _permissionsTarget = user;
        _effectivePermissions = null;
        _loadingPermissions = true;

        var client = AdminAccess;
        if (client is null)
        {
            _loadingPermissions = false;
            _modalError = "No server connection is bound.";
            return;
        }

        var generation = _generation;
        var result = await client.GetUserEffectivePermissionsAsync(user.UserId);
        if (!IsCurrent(generation) || _permissionsTarget?.UserId != user.UserId) return;

        _loadingPermissions = false;
        if (result.Succeeded && result.Data is not null)
        {
            _effectivePermissions = result.Data;
        }
        else
        {
            _modalError = result.Detail;
        }
    }

    private void CloseModals()
    {
        _createModalOpen = false;
        _editRolesTarget = null;
        _resetPasswordTarget = null;
        _permissionsTarget = null;
        _effectivePermissions = null;
        _loadingPermissions = false;
        _modalError = null;
    }

    private static void ToggleRoleSelection(HashSet<string> target, string roleName, ChangeEventArgs e)
    {
        var isChecked = e.Value is bool b ? b : string.Equals(e.Value?.ToString(), "true", StringComparison.OrdinalIgnoreCase);
        if (isChecked) target.Add(roleName);
        else target.Remove(roleName);
    }

    private async Task SubmitCreateUserAsync()
    {
        if (_busy || AdminAccess is null) return;
        _modalError = null;

        var request = TryBuildCreateUserRequest();
        if (request is null) return;

        var generation = _generation;
        await Notifications.RunGuardedAsync(
            () => ExecuteCreateUserAsync(request, generation),
            setBusy: busy => { if (IsCurrent(generation)) { _busy = busy; StateHasChanged(); } },
            failureMessage: "Couldn't create user");
    }

    private CreateAdminUserRequest? TryBuildCreateUserRequest()
    {
        var username = _newUsername.Trim();
        if (string.IsNullOrWhiteSpace(username))
        {
            _modalError = "Username is required.";
            return null;
        }

        if (string.Equals(username, "admin", StringComparison.OrdinalIgnoreCase))
        {
            _modalError = "The username 'admin' is reserved for the built-in administrator account.";
            return null;
        }

        if (_newPassword.Length < 8)
        {
            _modalError = "Password must be at least 8 characters.";
            return null;
        }

        return new CreateAdminUserRequest
        {
            Username = username,
            DisplayName = string.IsNullOrWhiteSpace(_newDisplayName) ? username : _newDisplayName.Trim(),
            Email = string.IsNullOrWhiteSpace(_newEmail) ? null : _newEmail.Trim(),
            Password = _newPassword,
            Roles = _newUserRoles.Count > 0 ? _newUserRoles.ToArray() : ["viewer"],
        };
    }

    private async Task ExecuteCreateUserAsync(CreateAdminUserRequest request, int generation)
    {
        var result = await AdminAccess!.CreateUserAsync(request);
        if (!IsCurrent(generation)) return;

        if (!result.Succeeded)
        {
            _modalError = result.Detail;
            return;
        }

        CloseModals();
        _statusBannerError = false;
        _statusBanner = result.Detail;
        Notifications.Success(result.Detail);
        await RefreshUsersOnlyAsync(generation);
    }

    private async Task SubmitEditRolesAsync()
    {
        if (_busy || _editRolesTarget is null || AdminAccess is null) return;
        _modalError = null;

        var generation = _generation;
        var userId = _editRolesTarget.UserId;
        var roles = _editUserRoles.ToArray();

        await Notifications.RunGuardedAsync(
            async () =>
            {
                var result = await AdminAccess.UpdateUserRolesAsync(userId, roles);
                if (!IsCurrent(generation)) return;

                if (!result.Succeeded)
                {
                    _modalError = result.Detail;
                    return;
                }

                CloseModals();
                _statusBannerError = false;
                _statusBanner = result.Detail;
                Notifications.Success(result.Detail);
                await RefreshUsersOnlyAsync(generation);
            },
            setBusy: busy => { if (IsCurrent(generation)) { _busy = busy; StateHasChanged(); } },
            failureMessage: "Couldn't update user roles");
    }

    private async Task SubmitResetPasswordAsync()
    {
        if (_busy || _resetPasswordTarget is null || AdminAccess is null) return;
        _modalError = null;

        if (!ValidateResetPassword()) return;

        var generation = _generation;
        var userId = _resetPasswordTarget.UserId;
        var password = _resetPassword;

        await Notifications.RunGuardedAsync(
            () => ExecuteResetPasswordAsync(userId, password, generation),
            setBusy: busy => { if (IsCurrent(generation)) { _busy = busy; StateHasChanged(); } },
            failureMessage: "Couldn't reset password");
    }

    private bool ValidateResetPassword()
    {
        if (_resetPassword.Length < 8)
        {
            _modalError = "Password must be at least 8 characters.";
            return false;
        }

        if (!string.Equals(_resetPassword, _resetPasswordConfirm, StringComparison.Ordinal))
        {
            _modalError = "Passwords do not match.";
            return false;
        }

        return true;
    }

    private async Task ExecuteResetPasswordAsync(string userId, string password, int generation)
    {
        var result = await AdminAccess!.ResetUserPasswordAsync(userId, password);
        if (!IsCurrent(generation)) return;

        if (!result.Succeeded)
        {
            _modalError = result.Detail;
            return;
        }

        CloseModals();
        _statusBannerError = false;
        _statusBanner = result.Detail;
        Notifications.Success(result.Detail);
    }

    private void ConfirmDeprovision(AdminUserSummary user)
    {
        if (_confirm is null || _busy) return;
        var generation = _generation;
        _confirm.Open(
            title: $"Remove user '{user.DisplayName}'?",
            onConfirm: () => DeprovisionAsync(user.UserId, generation),
            body: $"Deprovisions '{user.UserId}' and revokes active sessions. This cannot be undone.",
            confirmLabel: "Remove user");
    }

    private async Task DeprovisionAsync(string userId, int generation)
    {
        if (_busy || !IsCurrent(generation) || AdminAccess is null) return;

        await Notifications.RunGuardedAsync(
            async () =>
            {
                var result = await AdminAccess.DeprovisionUserAsync(userId);
                if (!IsCurrent(generation)) return;

                if (!result.Succeeded)
                {
                    _statusBannerError = true;
                    _statusBanner = result.Detail;
                    return;
                }

                _statusBannerError = false;
                _statusBanner = result.Detail;
                Notifications.Success(result.Detail);
                await RefreshUsersOnlyAsync(generation);
            },
            setBusy: busy => { if (IsCurrent(generation)) { _busy = busy; StateHasChanged(); } },
            failureMessage: "Couldn't remove user");
    }

    private async Task RefreshUsersOnlyAsync(int generation)
    {
        if (AdminAccess is null) return;
        var usersResult = await AdminAccess.ListUsersAsync();
        if (!IsCurrent(generation)) return;
        if (usersResult.Succeeded)
        {
            _users = usersResult.Users;
        }
    }

    private static string FormatIdentitySubtitle(AdminUserSummary user)
    {
        if (!string.IsNullOrWhiteSpace(user.Email) && !string.Equals(user.Email, user.UserId, StringComparison.OrdinalIgnoreCase))
        {
            return $"{user.UserId} · {user.Email}";
        }
        return user.UserId;
    }

    private static string FormatTimestamp(DateTimeOffset timestamp) =>
        timestamp == DateTimeOffset.MinValue
            ? "—"
            : timestamp.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    public void Dispose()
    {
        _disposed = true;
        _generation++;
    }
}
