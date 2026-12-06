using System.Globalization;
using Honua.Console.Contracts;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Pages;

public partial class OperateApiKeysPage
{
    private IHonuaAdminOperateClient? _client;
    private IConsoleAuthorityBindingValidator? _authority;
    private IConsoleEnvironmentProfileStore? _profiles;
    private IConsoleAuthorityChangeSource? _authorityChanges;
    private IOperateTransitionDataSource? _operateData;
    private ConsoleConfirmDialog? _confirm;

    private IReadOnlyList<AdminApiKeyResponse> _keys = [];
    private IReadOnlyList<OperateServiceDetail> _services = [];
    private HonuaAdminEndpointIssue? _issue;
    private HonuaAdminEndpointIssue? _readIssue;
    private string? _statusMessage;

    private OperateSectionStatus ReadStatus => _readIssue?.State == "Missing permission"
        ? OperateSectionStatus.Forbidden
        : Enum.TryParse<OperateSectionStatus>(_readIssue?.State, out var status) ? status : OperateSectionStatus.Unavailable;

    private string? _binding;
    private string? _secret;
    private string? _secretHeading;

    // Create form state
    private string _name = string.Empty;
    private string _kind = "standard";
    private IReadOnlyList<string> _selectedPermissions = [];
    private string _expiryPreset = "never";
    private DateTime? _expiry;
    private readonly List<string> _createReferrers = [];
    private readonly List<string> _createIpRanges = [];
    private string _createReferrerInput = string.Empty;
    private string _createIpInput = string.Empty;

    // Edit restrictions modal state
    private AdminApiKeyResponse? _editingRestrictionsKey;
    private readonly List<string> _editReferrers = [];
    private readonly List<string> _editIpRanges = [];
    private string _editReferrerInput = string.Empty;
    private string _editIpInput = string.Empty;

    private bool _busy;
    private bool _loading;
    private bool _needsRefresh;
    private bool _disposed;
    private int _generation;

    protected override async Task OnInitializedAsync()
    {
        _client = Services.GetService<IHonuaAdminOperateClient>();
        _authority = Services.GetService<IConsoleAuthorityBindingValidator>();
        _operateData = Services.GetService<IOperateTransitionDataSource>();
        _authorityChanges = _authority as IConsoleAuthorityChangeSource;
        if (_authorityChanges is not null) _authorityChanges.Changed += ProfileChanged;
        _profiles = Services.GetService<IConsoleEnvironmentProfileStore>();
        if (_profiles is not null) _profiles.ActiveProfileChanged += ProfileChanged;
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        if (_busy) return;
        ClearSensitiveState();
        if (Services.GetService<ConsoleV4Options>()?.Enabled != true || _client is null || _authority is null)
        {
            _readIssue = new("Unsupported", "API keys", "Operator-bound API-key management is unavailable in this Console environment.");
            return;
        }

        _busy = _loading = true;
        var generation = _generation;
        try
        {
            var binding = await _authority.CaptureAsync();
            if (binding is null) { TargetChanged(); return; }
            var result = await _client.ListApiKeysBoundAsync(binding);
            if (generation != _generation || !await CurrentAsync(binding)) return;
            _readIssue = result.Issue;
            _binding = result.Issue is null && result.Data is not null ? binding : null;
            _keys = result.Data ?? [];
            _needsRefresh = false;
            if (_binding is not null)
            {
                await LoadServiceCatalogAsync(generation);
            }
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException)
        {
            _readIssue = new("Unavailable", "API keys", "The server could not be reached. Refresh to try reading keys again.");
        }
        finally { _busy = _loading = false; }
    }

    private async Task LoadServiceCatalogAsync(int generation)
    {
        if (_operateData is null) return;
        try
        {
            var view = await _operateData.GetServicesViewAsync();
            if (generation == _generation)
            {
                _services = view.Services;
            }
        }
        catch
        {
            // Catalog lookup is optional for scope builder dropdowns.
        }
    }

    private async Task<bool> CurrentAsync(string binding)
    {
        if (_disposed) return false;
        if (_authority is not null && await _authority.IsCurrentAsync(binding)) return !_disposed;
        TargetChanged();
        return false;
    }

    private void OnPermissionsChanged(IReadOnlyList<string> permissions) => _selectedPermissions = permissions;

    private void OnKeyKindChanged(string kind) => _kind = kind;

    private void AddCreateReferrer()
    {
        var value = _createReferrerInput.Trim();
        if (value.Length > 0 && !_createReferrers.Contains(value, StringComparer.OrdinalIgnoreCase))
        {
            _createReferrers.Add(value);
        }

        _createReferrerInput = string.Empty;
    }

    private void AddCreateIp()
    {
        var value = _createIpInput.Trim();
        if (value.Length > 0 && !_createIpRanges.Contains(value, StringComparer.OrdinalIgnoreCase))
        {
            _createIpRanges.Add(value);
        }

        _createIpInput = string.Empty;
    }

    private DateTimeOffset? ResolveExpiry() => _expiryPreset switch
    {
        "30d" => DateTimeOffset.UtcNow.AddDays(30),
        "90d" => DateTimeOffset.UtcNow.AddDays(90),
        "365d" => DateTimeOffset.UtcNow.AddDays(365),
        "custom" when _expiry is { } custom => new DateTimeOffset(DateTime.SpecifyKind(custom, DateTimeKind.Utc)),
        _ => null,
    };

    private async Task CreateAsync()
    {
        if (_busy || _needsRefresh || _secret is not null || _binding is not { } binding || _client is null) return;
        if (string.IsNullOrWhiteSpace(_name) || _selectedPermissions.Count == 0)
        {
            _issue = new("Invalid request", "API keys", "Enter a name and select at least one permission.");
            return;
        }
        if (_expiryPreset == "custom" && _expiry is null)
        {
            _issue = new("Invalid request", "API keys", "Choose an expiry date.");
            return;
        }

        _busy = true;
        _needsRefresh = true;
        _issue = null;
        _statusMessage = null;
        var generation = _generation;
        try
        {
            if (!await CurrentAsync(binding) || generation != _generation) return;
            var request = new CreateAdminApiKeyRequest
            {
                Name = _name.Trim(),
                Permissions = _selectedPermissions.ToArray(),
                Kind = string.Equals(_kind, "agent", StringComparison.OrdinalIgnoreCase) ? "agent" : "standard",
                ExpiresAt = ResolveExpiry(),
                AllowedReferrers = _createReferrers.Count > 0 ? _createReferrers.ToArray() : null,
                AllowedIpRanges = _createIpRanges.Count > 0 ? _createIpRanges.ToArray() : null,
            };
            var result = await _client.CreateApiKeyAsync(new(binding, request));
            if (generation != _generation || !await CurrentAsync(binding)) return;
            if (_authority is null || !await _authority.RevalidateAsync(binding)) { TargetChanged(); return; }
            if (_disposed || generation != _generation) return;
            AcceptCreatedKey(result);
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException) { Unverified(); }
        finally { _busy = false; }
    }

    private void AcceptCreatedKey(HonuaAdminEndpointResult<AdminApiKeySecretResponse> result)
    {
        _issue = result.Issue;
        if (result.Issue is null && result.Data is { } created && !string.IsNullOrWhiteSpace(created.Key))
        {
            _keys = [created.ApiKey, .. _keys];
            _secret = created.Key;
            _secretHeading = "Save your API key";
            _name = string.Empty;
            _kind = "standard";
            _selectedPermissions = [];
            _expiryPreset = "never";
            _expiry = null;
            _createReferrers.Clear();
            _createIpRanges.Clear();
            _createReferrerInput = string.Empty;
            _createIpInput = string.Empty;
            _needsRefresh = false;
        }
        else _issue ??= new("Outcome unverified", "API keys", "The server did not return the new secret. Refresh the list and revoke the key before creating a replacement.");
    }

    private void ConfirmRotate(AdminApiKeyResponse key)
    {
        if (_busy || _needsRefresh || _secret is not null || _binding is not { } binding) return;
        var rotate = EventCallback.Factory.Create(this, () => RotateAsync(key.Id, binding));
        _confirm?.Open($"Rotate {key.Name}?", () => rotate.InvokeAsync(),
            "Rotating issues a new secret immediately and invalidates the previous key secret.",
            confirmLabel: "Rotate key");
    }

    private async Task RotateAsync(Guid id, string binding)
    {
        if (_busy || _needsRefresh || _binding != binding || _client is null) return;
        _busy = true;
        _needsRefresh = true;
        _secret = null;
        _issue = null;
        _statusMessage = null;
        var generation = _generation;
        try
        {
            if (!await CurrentAsync(binding) || generation != _generation) return;
            var result = await _client.RotateApiKeyAsync(new(binding, id));
            if (generation != _generation || !await CurrentAsync(binding)) return;
            if (_authority is null || !await _authority.RevalidateAsync(binding)) { TargetChanged(); return; }
            if (_disposed || generation != _generation) return;
            _issue = result.Issue;
            if (result.Issue is null && result.Data is { } rotated && !string.IsNullOrWhiteSpace(rotated.Key))
            {
                _keys = _keys.Select(k => k.Id == id ? rotated.ApiKey : k).ToArray();
                _secret = rotated.Key;
                _secretHeading = $"Save rotated key · {rotated.ApiKey.Name}";
                _needsRefresh = false;
            }
            else _issue ??= new("Outcome unverified", "API keys", "Refresh the list to confirm whether the key was rotated.");
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException) { Unverified(); }
        finally { _busy = false; }
    }

    private void OpenRestrictionsEditor(AdminApiKeyResponse key)
    {
        _editingRestrictionsKey = key;
        _editReferrers.Clear();
        if (key.AllowedReferrers is not null) _editReferrers.AddRange(key.AllowedReferrers);
        _editIpRanges.Clear();
        if (key.AllowedIpRanges is not null) _editIpRanges.AddRange(key.AllowedIpRanges);
        _editReferrerInput = string.Empty;
        _editIpInput = string.Empty;
    }

    private void CloseRestrictionsEditor()
    {
        if (_busy) return;
        _editingRestrictionsKey = null;
    }

    private void AddEditReferrer()
    {
        var value = _editReferrerInput.Trim();
        if (value.Length > 0 && !_editReferrers.Contains(value, StringComparer.OrdinalIgnoreCase))
        {
            _editReferrers.Add(value);
        }

        _editReferrerInput = string.Empty;
    }

    private void AddEditIp()
    {
        var value = _editIpInput.Trim();
        if (value.Length > 0 && !_editIpRanges.Contains(value, StringComparer.OrdinalIgnoreCase))
        {
            _editIpRanges.Add(value);
        }

        _editIpInput = string.Empty;
    }

    private async Task SaveRestrictionsAsync()
    {
        if (_busy || _needsRefresh || _editingRestrictionsKey is not { } target || _binding is not { } binding || _client is null)
        {
            return;
        }

        _busy = true;
        _issue = null;
        _statusMessage = null;
        var generation = _generation;
        try
        {
            if (!await CurrentAsync(binding) || generation != _generation) return;
            var update = new AdminApiKeyRestrictionsUpdate(
                target.Id,
                new UpdateAdminApiKeyRestrictionsRequest
                {
                    AllowedReferrers = _editReferrers.ToArray(),
                    AllowedIpRanges = _editIpRanges.ToArray(),
                });
            var result = await _client.UpdateApiKeyRestrictionsAsync(new(binding, update));
            if (generation != _generation || !await CurrentAsync(binding)) return;
            _issue = result.Issue;
            if (result.Issue is null && result.Data is { } updated)
            {
                _keys = _keys.Select(k => k.Id == target.Id ? updated : k).ToArray();
                _editingRestrictionsKey = null;
                _statusMessage = $"Updated restrictions for '{updated.Name}'.";
            }
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException) { Unverified(); }
        finally { _busy = false; }
    }

    private void ConfirmRevoke(AdminApiKeyResponse key)
    {
        if (_busy || _needsRefresh || _binding is not { } binding) return;
        var revoke = EventCallback.Factory.Create(this, () => RevokeAsync(key.Id, binding));
        _confirm?.Open($"Revoke {key.Name}?", () => revoke.InvokeAsync(),
            "Applications using this key will lose access. This cannot be undone.");
    }

    private async Task RevokeAsync(Guid id, string binding)
    {
        if (_busy || _needsRefresh || _binding != binding || _client is null) return;
        _busy = true;
        _needsRefresh = true;
        _secret = null;
        _issue = null;
        _statusMessage = null;
        var generation = _generation;
        try
        {
            if (!await CurrentAsync(binding) || generation != _generation) return;
            var result = await _client.RevokeApiKeyAsync(new(binding, id));
            if (generation != _generation || !await CurrentAsync(binding)) return;
            _issue = result.Issue;
            if (result.Issue is null && result.Data is { } revoked)
            {
                _keys = _keys.Select(key => key.Id == id ? revoked : key).ToArray();
                _needsRefresh = false;
            }
            else _issue ??= new("Outcome unverified", "API keys", "Refresh the list to confirm whether the key was revoked before trying again.");
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException) { Unverified(); }
        finally { _busy = false; }
    }

    private void Unverified() => _issue = new(ConsoleWriteOutcome.UnverifiedState, "API keys", ConsoleWriteOutcome.UnverifiedDetail);
    private void DismissSecret() { _secret = null; _secretHeading = null; }
    private static string Expiry(DateTimeOffset? expiry) => expiry?.ToUniversalTime().ToString("u", CultureInfo.InvariantCulture) ?? "Never";
    private static string FormatOptionalTime(DateTimeOffset? value) => value?.ToLocalTime().ToString("g", CultureInfo.InvariantCulture) ?? "Never";

    private static string FormatRestrictions(AdminApiKeyResponse key)
    {
        var parts = new List<string>();
        if (key.AllowedReferrers is { Count: > 0 } refs) parts.Add($"{refs.Count} origin(s)");
        if (key.AllowedIpRanges is { Count: > 0 } ips) parts.Add($"{ips.Count} IP/CIDR");
        return parts.Count == 0 ? "Unrestricted" : string.Join(" · ", parts);
    }

    private static string StatusBadgeClass(string status) => status.ToLowerInvariant() switch
    {
        "active" => "console-status-ok",
        "revoked" => "console-status-danger",
        "expired" => "console-status-warn",
        _ => "console-status-neutral",
    };

    private void ProfileChanged()
    {
        if (_disposed) return;
        _ = InvokeAsync(() => { if (_disposed) return; TargetChanged(); StateHasChanged(); });
    }

    private void TargetChanged()
    {
        ClearSensitiveState();
        _issue = new("Target changed", "API keys", "The operator or environment changed. Refresh before managing keys. Confirm any pending change on the original server before repeating it.");
    }

    private void ClearSensitiveState()
    {
        _generation++;
        _secret = _secretHeading = _binding = _statusMessage = null;
        _editingRestrictionsKey = null;
        _keys = [];
        _name = string.Empty;
        _kind = "standard";
        _selectedPermissions = [];
        _expiryPreset = "never";
        _expiry = null;
        _createReferrers.Clear();
        _createIpRanges.Clear();
        _createReferrerInput = _createIpInput = string.Empty;
        _issue = _readIssue = null;
    }

    public void Dispose()
    {
        _disposed = true;
        ClearSensitiveState();
        if (_profiles is not null) _profiles.ActiveProfileChanged -= ProfileChanged;
        if (_authorityChanges is not null) _authorityChanges.Changed -= ProfileChanged;
    }
}
