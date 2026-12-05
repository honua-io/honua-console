using Honua.Console.Contracts;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Pages;

public partial class OperateAccessRolesPage
{
    private const string CustomValue = "__custom__";

    [Inject]
    private NavigationManager Navigation { get; set; } = default!;

    [SupplyParameterFromQuery(Name = "environment")]
    private string? Environment { get; set; }

    private IAdminAccessClient? AdminAccess => Services.GetService<IAdminAccessClient>();

    private bool _loading = true;
    private bool _bound;
    private bool _retiredEnvironmentLink;
    private bool _saving;
    private string? _loadError;
    private string? _loadErrorState;
    private string? _statusBanner;
    private bool _statusBannerError;

    private IReadOnlyList<AdminRoleSummary> _roles = [];
    private IReadOnlyList<OperateServiceDetail> _catalogServices = [];

    private bool _editorOpen;
    private bool _editorReadOnly;
    private bool _loadingPermissions;
    private bool _permissionsLoadFailed;
    private string? _permissionsLoadError;
    private AdminRoleSummary? _editingRole;
    private AdminRoleSummary? _permissionsSourceRole;
    private string _editorName = string.Empty;
    private string _editorDescription = string.Empty;
    private readonly List<AdminPermissionGrant> _editorGrants = [];
    private string? _editorError;

    private string _grantService = "*";
    private string _grantLayer = "*";
    private bool _customServiceMode;
    private bool _customLayerMode;
    private readonly HashSet<string> _selectedOperations = new(StringComparer.OrdinalIgnoreCase) { "query", "metadata" };

    private ConsoleConfirmDialog? _confirm;
    private string? _loadedEnvironmentKey;
    private int _generation;
    private bool _disposed;

    private int BuiltInCount => _roles.Count(r => r.IsBuiltIn);
    private int CustomCount => _roles.Count(r => !r.IsBuiltIn);

    private string EditorHeading => _editorReadOnly
        ? $"Role details · {_editingRole?.Name}"
        : _editingRole is null
            ? "Create custom role"
            : $"Edit role · {_editingRole.Name}";

    private string ServiceSelectValue => _customServiceMode
        ? CustomValue
        : string.Equals(_grantService, "*", StringComparison.Ordinal) || _catalogServices.Any(s => string.Equals(s.Name, _grantService, StringComparison.Ordinal))
            ? _grantService
            : CustomValue;

    private string LayerSelectValue => _customLayerMode
        ? CustomValue
        : string.Equals(_grantLayer, "*", StringComparison.Ordinal) || LayersForSelectedService.Any(l => string.Equals(l.Name, _grantLayer, StringComparison.Ordinal))
            ? _grantLayer
            : CustomValue;

    private IReadOnlyList<OperateServiceLayer> LayersForSelectedService
    {
        get
        {
            if (string.Equals(_grantService, "*", StringComparison.Ordinal))
            {
                return _catalogServices
                    .SelectMany(s => s.Layers)
                    .DistinctBy(l => l.Name, StringComparer.OrdinalIgnoreCase)
                    .OrderBy(l => l.Name, StringComparer.OrdinalIgnoreCase)
                    .ToArray();
            }

            var service = _catalogServices.FirstOrDefault(s => string.Equals(s.Name, _grantService, StringComparison.OrdinalIgnoreCase));
            return service?.Layers.OrderBy(l => l.Name, StringComparer.OrdinalIgnoreCase).ToArray() ?? [];
        }
    }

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
            _roles = [];
            CloseEditor();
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
        CloseEditor();

        var client = AdminAccess;
        if (client is null)
        {
            _bound = false;
            _loadErrorState = "Missing binding";
            _loadError = "Configure Honua:Server:BaseUrl or HONUA_SERVER_BASE_URL to manage roles on honua-server.";
            _loading = false;
            return;
        }

        var rolesResult = await client.ListRolesAsync();
        if (!IsCurrent(generation)) return;

        _bound = rolesResult.Bound;
        if (!rolesResult.Succeeded)
        {
            _loadErrorState = rolesResult.State ?? "Unavailable";
            _loadError = rolesResult.Detail ?? "Could not load roles from honua-server.";
            _roles = [];
        }
        else
        {
            _roles = rolesResult.Roles;
            await LoadCatalogServicesSafelyAsync(generation);
        }

        if (IsCurrent(generation)) _loading = false;
    }

    private async Task LoadCatalogServicesSafelyAsync(int generation)
    {
        var operateData = Services.GetService<IOperateTransitionDataSource>();
        if (operateData is null) return;

        try
        {
            var servicesView = await operateData.GetServicesViewAsync();
            if (IsCurrent(generation))
            {
                _catalogServices = servicesView.Services;
            }
        }
        catch
        {
            // Catalog lookup is a helper for dropdowns; custom input fallback remains available.
        }
    }

    private void OpenCreateRole()
    {
        _editorOpen = true;
        _editorReadOnly = false;
        _editingRole = null;
        _permissionsSourceRole = null;
        _loadingPermissions = false;
        _permissionsLoadFailed = false;
        _permissionsLoadError = null;
        _editorName = string.Empty;
        _editorDescription = string.Empty;
        _editorGrants.Clear();
        _editorError = null;
        ResetGrantBuilder();
    }

    private async Task OpenEditRoleAsync(AdminRoleSummary role)
    {
        _editorOpen = true;
        _editorReadOnly = false;
        _editingRole = role;
        _permissionsSourceRole = role;
        _editorName = role.Name;
        _editorDescription = role.Description ?? string.Empty;
        _editorGrants.Clear();
        _editorError = null;
        ResetGrantBuilder();

        await PopulateEditorGrantsAsync(role);
    }

    private async Task OpenViewRoleAsync(AdminRoleSummary role)
    {
        _editorOpen = true;
        _editorReadOnly = true;
        _editingRole = role;
        _permissionsSourceRole = role;
        _editorName = role.Name;
        _editorDescription = role.Description ?? string.Empty;
        _editorGrants.Clear();
        _editorError = null;

        await PopulateEditorGrantsAsync(role);
    }

    private async Task OpenCloneRoleAsync(AdminRoleSummary role)
    {
        OpenCloneRole(role);
        await PopulateEditorGrantsAsync(role);
    }

    private void OpenCloneRole(AdminRoleSummary role)
    {
        _editorOpen = true;
        _editorReadOnly = false;
        _editingRole = null;
        _permissionsSourceRole = role;
        _editorName = $"{role.Name}-custom";
        _editorDescription = string.IsNullOrWhiteSpace(role.Description)
            ? $"Cloned from {role.Name}"
            : role.Description;
        _editorGrants.Clear();
        _editorGrants.AddRange(role.Permissions);
        _editorError = null;
        _loadingPermissions = false;
        _permissionsLoadFailed = false;
        _permissionsLoadError = null;
        ResetGrantBuilder();
    }

    private async Task PopulateEditorGrantsAsync(AdminRoleSummary role)
    {
        if (role.Permissions.Count > 0)
        {
            _editorGrants.Clear();
            _editorGrants.AddRange(role.Permissions);
            _loadingPermissions = false;
            _permissionsLoadFailed = false;
            _permissionsLoadError = null;
            return;
        }

        if (AdminAccess is null)
        {
            MarkPermissionsLoadFailed("No Honua server connection is bound.");
            return;
        }

        var generation = _generation;
        _loadingPermissions = true;
        _permissionsLoadFailed = false;
        _permissionsLoadError = null;

        var permResult = await AdminAccess.GetRolePermissionsAsync(role.RoleId);
        if (!IsCurrent(generation) || !_editorOpen) return;

        _loadingPermissions = false;
        if (permResult.Succeeded && permResult.Data is not null)
        {
            _editorGrants.Clear();
            _editorGrants.AddRange(permResult.Data);
            return;
        }

        MarkPermissionsLoadFailed(permResult.Detail);
    }

    private Task RetryLoadEditorPermissionsAsync() =>
        _permissionsSourceRole is { } role ? PopulateEditorGrantsAsync(role) : Task.CompletedTask;

    private void MarkPermissionsLoadFailed(string detail)
    {
        _loadingPermissions = false;
        _permissionsLoadFailed = true;
        _permissionsLoadError = $"Existing permissions could not be loaded ({detail}). Saving is disabled to protect existing grants.";
    }

    private void CloseEditor()
    {
        _editorOpen = false;
        _editorReadOnly = false;
        _loadingPermissions = false;
        _permissionsLoadFailed = false;
        _permissionsLoadError = null;
        _editingRole = null;
        _permissionsSourceRole = null;
        _editorError = null;
    }

    private void ResetGrantBuilder()
    {
        _grantService = "*";
        _grantLayer = "*";
        _customServiceMode = false;
        _customLayerMode = false;
        _selectedOperations.Clear();
        _selectedOperations.Add("query");
        _selectedOperations.Add("metadata");
    }

    private void OnGrantServiceChanged(ChangeEventArgs e)
    {
        var value = e.Value?.ToString() ?? "*";
        if (string.Equals(value, CustomValue, StringComparison.Ordinal))
        {
            _customServiceMode = true;
            _grantService = string.Empty;
        }
        else
        {
            _customServiceMode = false;
            _grantService = value;
            _grantLayer = "*";
            _customLayerMode = false;
        }
    }

    private void OnGrantLayerChanged(ChangeEventArgs e)
    {
        var value = e.Value?.ToString() ?? "*";
        if (string.Equals(value, CustomValue, StringComparison.Ordinal))
        {
            _customLayerMode = true;
            _grantLayer = string.Empty;
        }
        else
        {
            _customLayerMode = false;
            _grantLayer = value;
        }
    }

    private void ToggleOperation(string wireName, ChangeEventArgs e)
    {
        var isChecked = e.Value is bool b ? b : string.Equals(e.Value?.ToString(), "true", StringComparison.OrdinalIgnoreCase);
        if (isChecked) _selectedOperations.Add(wireName);
        else _selectedOperations.Remove(wireName);
    }

    private void AddSelectedGrants()
    {
        var service = string.IsNullOrWhiteSpace(_grantService) ? "*" : _grantService.Trim();
        var layer = string.IsNullOrWhiteSpace(_grantLayer) ? "*" : _grantLayer.Trim();

        foreach (var op in _selectedOperations)
        {
            AddUniqueGrant(new AdminPermissionGrant
            {
                Service = service,
                Layer = layer,
                Operation = op,
            });
        }
    }

    private void ApplyReadOnlyPreset()
    {
        AddUniqueGrant(new AdminPermissionGrant { Service = "*", Layer = "*", Operation = "query" });
        AddUniqueGrant(new AdminPermissionGrant { Service = "*", Layer = "*", Operation = "metadata" });
    }

    private void ApplyEditorPreset()
    {
        foreach (var op in new[] { "query", "insert", "update", "delete", "metadata" })
        {
            AddUniqueGrant(new AdminPermissionGrant { Service = "*", Layer = "*", Operation = op });
        }
    }

    private void ApplyAdminPreset()
    {
        AddUniqueGrant(new AdminPermissionGrant { Service = "*", Layer = "*", Operation = "*" });
    }

    private void AddUniqueGrant(AdminPermissionGrant grant)
    {
        var exists = _editorGrants.Any(g =>
            string.Equals(g.Service, grant.Service, StringComparison.OrdinalIgnoreCase)
            && string.Equals(g.Layer, grant.Layer, StringComparison.OrdinalIgnoreCase)
            && string.Equals(g.Operation, grant.Operation, StringComparison.OrdinalIgnoreCase));
        if (!exists)
        {
            _editorGrants.Add(grant);
        }
    }

    private void RemoveGrant(AdminPermissionGrant grant) => _editorGrants.Remove(grant);

    private async Task SaveRoleAsync()
    {
        if (_saving || _editorReadOnly || _loadingPermissions || _permissionsLoadFailed || AdminAccess is null) return;
        _editorError = null;

        var name = _editorName.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            _editorError = "Role name is required.";
            return;
        }

        var draft = new RoleSaveDraft(
            name,
            string.IsNullOrWhiteSpace(_editorDescription) ? null : _editorDescription.Trim(),
            _editorGrants.ToArray());
        var generation = _generation;

        await Notifications.RunGuardedAsync(
            () => PersistRoleAndPermissionsAsync(draft, generation),
            setBusy: busy => { if (IsCurrent(generation)) { _saving = busy; StateHasChanged(); } },
            failureMessage: "Couldn't save role");
    }

    private async Task PersistRoleAndPermissionsAsync(RoleSaveDraft draft, int generation)
    {
        var targetRoleId = await UpsertRoleDefinitionAsync(draft, generation);
        if (targetRoleId is null || !IsCurrent(generation)) return;

        var permResult = await AdminAccess!.SetRolePermissionsAsync(targetRoleId.Value, draft.Grants);
        if (!IsCurrent(generation)) return;
        if (!permResult.Succeeded)
        {
            _editorError = permResult.Detail;
            return;
        }

        var message = _editingRole is null
            ? $"Created role '{draft.Name}' with {draft.Grants.Length} permission grant(s)."
            : $"Saved role '{draft.Name}' with {draft.Grants.Length} permission grant(s).";

        CloseEditor();
        _statusBannerError = false;
        _statusBanner = message;
        Notifications.Success(message);
        await RefreshRolesOnlyAsync(generation);
    }

    private async Task<Guid?> UpsertRoleDefinitionAsync(RoleSaveDraft draft, int generation)
    {
        if (_editingRole is null)
        {
            var createResult = await AdminAccess!.CreateRoleAsync(draft.Name, draft.Description);
            if (!IsCurrent(generation)) return null;
            if (!createResult.Succeeded || createResult.Data is null)
            {
                _editorError = createResult.Detail;
                return null;
            }
            return createResult.Data.RoleId;
        }

        var updateResult = await AdminAccess!.UpdateRoleAsync(new AdminRoleUpdateRequest
        {
            RoleId = _editingRole.RoleId,
            Name = draft.Name,
            Description = draft.Description,
        });
        if (!IsCurrent(generation)) return null;
        if (!updateResult.Succeeded)
        {
            _editorError = updateResult.Detail;
            return null;
        }
        return _editingRole.RoleId;
    }

    private sealed record RoleSaveDraft(string Name, string? Description, AdminPermissionGrant[] Grants);

    private void ConfirmDeleteRole(AdminRoleSummary role)
    {
        if (_confirm is null || _saving || role.IsBuiltIn) return;
        var generation = _generation;
        _confirm.Open(
            title: $"Delete role '{role.Name}'?",
            onConfirm: () => DeleteRoleAsync(role, generation),
            body: $"This permanently removes the custom role '{role.Name}' and its permission grants. This cannot be undone.",
            confirmLabel: "Delete role");
    }

    private async Task DeleteRoleAsync(AdminRoleSummary role, int generation)
    {
        if (_saving || !IsCurrent(generation) || AdminAccess is null) return;

        await Notifications.RunGuardedAsync(
            async () =>
            {
                var result = await AdminAccess.DeleteRoleAsync(role.RoleId);
                if (!IsCurrent(generation)) return;

                if (!result.Succeeded)
                {
                    _statusBannerError = true;
                    _statusBanner = result.Detail;
                    return;
                }

                if (_editingRole?.RoleId == role.RoleId) CloseEditor();
                _statusBannerError = false;
                _statusBanner = $"Deleted role '{role.Name}'.";
                Notifications.Success(_statusBanner);
                await RefreshRolesOnlyAsync(generation);
            },
            setBusy: busy => { if (IsCurrent(generation)) { _saving = busy; StateHasChanged(); } },
            failureMessage: $"Couldn't delete role '{role.Name}'");
    }

    private async Task RefreshRolesOnlyAsync(int generation)
    {
        if (AdminAccess is null) return;
        var rolesResult = await AdminAccess.ListRolesAsync();
        if (!IsCurrent(generation)) return;
        if (rolesResult.Succeeded)
        {
            _roles = rolesResult.Roles;
        }
    }

    private static IReadOnlyList<string> SummarizeGrants(IReadOnlyList<AdminPermissionGrant> grants) =>
        grants
            .GroupBy(g => (g.Service, g.Layer))
            .Select(group =>
            {
                var ops = string.Join(", ", group.Select(g => g.Operation).Distinct(StringComparer.OrdinalIgnoreCase));
                return $"{group.Key.Service}/{group.Key.Layer}: {ops}";
            })
            .Take(6)
            .ToArray();

    public void Dispose()
    {
        _disposed = true;
        _generation++;
    }
}
