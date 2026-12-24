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

    private IReadOnlyList<AdminApiKeyResponse>? _keys;
    private IReadOnlyList<OperateServiceDetail> _services = [];
    private HonuaAdminEndpointIssue? _issue;
    private HonuaAdminEndpointIssue? _readIssue;
    private string? _statusMessage;

    private OperateSectionStatus ReadStatus => _readIssue?.State == "Missing permission"
        ? OperateSectionStatus.Forbidden
        : Enum.TryParse<OperateSectionStatus>(_readIssue?.State, out var status) ? status : OperateSectionStatus.Unavailable;

    private string? _binding;
    private IssuedSecret? _secret;

    // Create form state
    private string _name = string.Empty;
    private string _kind = "standard";
    private IReadOnlyList<string> _selectedPermissions = [];
    private string _expiryPreset = "never";
    private DateTime? _expiry;
    private readonly TypedEntryList _createReferrers = new();
    private readonly TypedEntryList _createIpRanges = new();

    private AdminApiKeyResponse? _editingRestrictionsKey;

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
        _issue = _readIssue = null;
        _statusMessage = null;
        if (_client is null || _authority is null)
        {
            _readIssue = new("Unsupported", "API keys", "Operator-bound API-key management is unavailable in this Console environment.");
            return;
        }

        _busy = _loading = true;
        var generation = _generation;
        try
        {
            var binding = await _authority.CaptureAsync();
            if (binding is null || (_binding is not null && _binding != binding)) { TargetChanged(); return; }
            var result = await _client.ListApiKeysBoundAsync(binding);
            if (generation != _generation || !await CurrentAsync(binding)) return;
            _binding = binding;
            _readIssue = result.Issue;
            _keys = result.Issue is null ? result.Data ?? [] : null;
            if (_keys is not null)
            {
                _needsRefresh = false;
                await LoadServiceCatalogAsync(generation);
            }
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException)
        {
            _keys = null;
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

        _createReferrers.AddTyped();
        _createIpRanges.AddTyped();
        var generation = BeginKeyChange();
        try
        {
            if (!await CurrentAsync(binding) || generation != _generation) return;
            var result = await _client.CreateApiKeyAsync(new(binding, CreateRequest()));
            if (generation != _generation || !await CurrentAsync(binding)) return;
            AcceptCreatedKey(result);
            await RevealSecretAsync();
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException) { Unverified(); }
        finally { _busy = false; }
    }

    private CreateAdminApiKeyRequest CreateRequest() => new()
    {
        Name = _name.Trim(),
        Permissions = _selectedPermissions.ToArray(),
        Kind = string.Equals(_kind, "agent", StringComparison.OrdinalIgnoreCase) ? "agent" : "standard",
        ExpiresAt = ResolveExpiry(),
        AllowedReferrers = _createReferrers.Entries.Count > 0 ? _createReferrers.Entries.ToArray() : null,
        AllowedIpRanges = _createIpRanges.Entries.Count > 0 ? _createIpRanges.Entries.ToArray() : null,
    };

    private int BeginKeyChange()
    {
        _busy = true;
        _needsRefresh = true;
        _issue = null;
        _statusMessage = null;
        return _generation;
    }

    private void AcceptCreatedKey(HonuaAdminEndpointResult<AdminApiKeySecretResponse> result)
    {
        if (result.Issue is null && result.Data is { } created && !string.IsNullOrWhiteSpace(created.Key))
        {
            _keys = [created.ApiKey, .. _keys ?? []];
            _secret = new(created.ApiKey.Id, "Save your API key", created.Key);
            ClearCreateForm();
            _needsRefresh = false;
        }
        else ReportFailure(result.Issue, "The server did not return the new secret. Refresh the list and revoke the key before creating a replacement.");
    }

    private void ReportFailure(HonuaAdminEndpointIssue? issue, string unverifiedDetail)
    {
        _issue = issue ?? new(ConsoleWriteOutcome.UnverifiedState, "API keys", unverifiedDetail);
        _needsRefresh = !_issue.IsRefusal;
    }

    private async Task CheckSessionAsync()
    {
        if (_busy) return;
        _busy = true;
        try { await RevealSecretAsync(); }
        finally { _busy = false; }
    }

    // A check without an answer keeps the key, hidden, until another check.
    private async Task RevealSecretAsync()
    {
        if (_secret is not { Revealed: false } secret || _authority is null || _binding is not { } binding) return;
        var generation = _generation;
        var check = await _authority.CheckWithServerAsync(binding);
        if (_disposed || generation != _generation) return;
        if (check == ConsoleAuthorityCheck.Changed) TargetChanged();
        else _secret = secret with { Revealed = check == ConsoleAuthorityCheck.Current };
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
        if (_busy || _needsRefresh || _secret is not null || _binding != binding || _client is null) return;
        var generation = BeginKeyChange();
        try
        {
            if (!await CurrentAsync(binding) || generation != _generation) return;
            var result = await _client.RotateApiKeyAsync(new(binding, id));
            if (generation != _generation || !await CurrentAsync(binding)) return;
            if (result.Issue is null && result.Data is { } rotated && !string.IsNullOrWhiteSpace(rotated.Key))
            {
                ReplaceKey(rotated.ApiKey);
                _secret = new(id, $"Save rotated key · {rotated.ApiKey.Name}", rotated.Key);
                _needsRefresh = false;
                await RevealSecretAsync();
            }
            else ReportFailure(result.Issue, "Refresh the list to confirm whether the key was rotated.");
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException) { Unverified(); }
        finally { _busy = false; }
    }

    private void ReplaceKey(AdminApiKeyResponse key) =>
        _keys = _keys?.Select(existing => existing.Id == key.Id ? key : existing).ToArray();

    private void OpenRestrictionsEditor(AdminApiKeyResponse key)
    {
        _issue = null;
        _editingRestrictionsKey = key;
    }

    private void CloseRestrictionsEditor() => _editingRestrictionsKey = null;

    private async Task SaveRestrictionsAsync(UpdateAdminApiKeyRestrictionsRequest restrictions)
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
            var current = await _client.ListApiKeysBoundAsync(binding);
            if (generation != _generation || !await CurrentAsync(binding)) return;
            if (current is { Issue: null, Data: { } keys }) _keys = keys;
            _issue = ApiKeyRestrictionsCheck.RefusalFor(target, current);
            if (_issue is not null) return;
            var result = await _client.UpdateApiKeyRestrictionsAsync(new(binding, new(target.Id, restrictions)));
            if (generation != _generation || !await CurrentAsync(binding)) return;
            _issue = result.Issue;
            if (result.Issue is null && result.Data is { } updated)
            {
                ReplaceKey(updated);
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
        var generation = BeginKeyChange();
        try
        {
            if (!await CurrentAsync(binding) || generation != _generation) return;
            var result = await _client.RevokeApiKeyAsync(new(binding, id));
            if (generation != _generation || !await CurrentAsync(binding)) return;
            if (result.Issue is null && result.Data is { } revoked)
            {
                ReplaceKey(revoked);
                if (_secret?.KeyId == id) DismissSecret();
                _needsRefresh = false;
            }
            else ReportFailure(result.Issue, "Refresh the list to confirm whether the key was revoked before trying again.");
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException) { Unverified(); }
        finally { _busy = false; }
    }

    private void Unverified() => _issue = new(ConsoleWriteOutcome.UnverifiedState, "API keys", ConsoleWriteOutcome.UnverifiedDetail);
    private void DismissSecret() => _secret = null;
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
        _needsRefresh = false;
        _secret = null;
        _binding = _statusMessage = null;
        _editingRestrictionsKey = null;
        _keys = null;
        _issue = _readIssue = null;
        ClearCreateForm();
    }

    private void ClearCreateForm()
    {
        _name = string.Empty;
        _kind = "standard";
        _selectedPermissions = [];
        _expiryPreset = "never";
        _expiry = null;
        _createReferrers.Clear();
        _createIpRanges.Clear();
    }

    public void Dispose()
    {
        _disposed = true;
        ClearSensitiveState();
        if (_profiles is not null) _profiles.ActiveProfileChanged -= ProfileChanged;
        if (_authorityChanges is not null) _authorityChanges.Changed -= ProfileChanged;
    }

    private sealed record IssuedSecret(Guid KeyId, string Heading, string Value)
    {
        public bool Revealed { get; init; }

        // A record prints its members; the key itself must not reach a log.
        public override string ToString() => Heading;
    }
}
