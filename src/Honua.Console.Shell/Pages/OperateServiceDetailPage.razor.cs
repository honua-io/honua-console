using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

namespace Honua.Console.Shell.Pages;

public partial class OperateServiceDetailPage
{
    private bool _interactiveReady;
    private bool _loading = true;
    private ConsoleAgentUnsavedSummary _folderUnsaved = new();
    private ConsoleAgentUnsavedSummary _metadataUnsaved = new();

    private ConsoleAgentEntity? SelectedService => _service is null ? null : ConsoleAgentEntity.ForService(_service.Name);

    private ConsoleAgentPageContext AgentContext => new()
    {
        Route = $"/operate/services/{Uri.EscapeDataString(ServiceName)}/settings",
        Entities = SelectedService is { } entity ? [entity] : [],
        Selection = SelectedService is { } selected ? [selected] : [],
        Filters = new Dictionary<string, string> { ["tab"] = _selectedTab },
        Unsaved = new()
        {
            ChangedFieldCount = ChangedSettingsCount + _folderUnsaved.ChangedFieldCount + _metadataUnsaved.ChangedFieldCount,
            PendingOperationCount = (_loading ? 1 : 0) + (_savingProtocols ? 1 : 0) + (_savingAccess ? 1 : 0)
                + _folderUnsaved.PendingOperationCount + _metadataUnsaved.PendingOperationCount
        }
    };

    private int ChangedSettingsCount => !_settings.Bound ? 0 :
        (!_selectedProtocols.SetEquals(_settings.EnabledProtocols) ? 1 : 0)
        + (_allowAnonymous != _settings.AllowAnonymous ? 1 : 0)
        + (_allowAnonymousWrite != _settings.AllowAnonymousWrite ? 1 : 0)
        + (!SelectedReadRoles.SetEquals(_settings.AllowedRoles) ? 1 : 0)
        + (!SelectedWriteRoles.SetEquals(_settings.AllowedWriteRoles) ? 1 : 0);

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender)
        {
            _interactiveReady = true;
            StateHasChanged();
        }

        if (_focusPanel is { } panel)
        {
            _focusPanel = null;
            await panel.FocusAsync();
        }
    }

    private OperateServiceDetail? _service;
    private IReadOnlyList<OperateCapabilityState> _states = Array.Empty<OperateCapabilityState>();
    private OperateCapabilityState? _readFailure;

    // Curated fallback protocol set used when the server doesn't enumerate AvailableProtocols. Mirrors
    // honua-server's ServiceProtocols constants (the operator-facing serving protocols).
    private static readonly string[] FallbackProtocols =
    {
        "FeatureServer", "MapServer", "OgcFeatures", "Wms", "Wfs20", "Wmts",
        "OData", "OGC-API-Tiles", "Stac"
    };

    private ServiceSettingsView _settings = ServiceSettingsView.Unbound(string.Empty, "Loading…");
    private IReadOnlyList<string> _availableProtocols = Array.Empty<string>();
    private readonly HashSet<string> _selectedProtocols = new(StringComparer.OrdinalIgnoreCase);
    private bool _allowAnonymous;
    private bool _allowAnonymousWrite;
    private readonly HashSet<string> SelectedReadRoles = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> SelectedWriteRoles = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<string> _catalogRoleNames = [];
    private string _customReadRoleInput = string.Empty;
    private string _customWriteRoleInput = string.Empty;
    private string? _copiedEndpoint;
    private bool _savingProtocols;
    private bool _savingAccess;
    private Honua.Console.Shell.Components.ConsoleConfirmDialog? _accessConfirm;
    private ServiceConfigurationResult? _configResult;
    private string? _loadedServiceName;
    private int _serviceGeneration;
    private int _loadGeneration;
    private int _settingsGeneration;

    private IReadOnlyList<string> AllKnownRoleNames
    {
        get
        {
            var set = new HashSet<string>(_catalogRoleNames, StringComparer.OrdinalIgnoreCase);
            foreach (var role in SelectedReadRoles) set.Add(role);
            foreach (var role in SelectedWriteRoles) set.Add(role);
            return set.OrderBy(r => r, StringComparer.OrdinalIgnoreCase).ToArray();
        }
    }

    protected override async Task OnParametersSetAsync()
    {
        ResetServiceStateIfChanged();

        var serviceName = ServiceName;
        var generation = _serviceGeneration;
        var load = ++_loadGeneration;
        _loading = true;
        var view = await OperateData.GetServiceViewAsync(serviceName);
        if (generation != _serviceGeneration || load != _loadGeneration) return;

        _service = view.Services.FirstOrDefault(
            service => string.Equals(service.Name, serviceName, StringComparison.OrdinalIgnoreCase));
        _states = OperateCapabilityStateFilters.ForSurface(view.CapabilityStates, "Services", "Layers");
        _readFailure = _service is null ? view.CapabilityStates.ReadFailure() : null;

        await LoadSettingsAsync(serviceName, generation);
        if (generation == _serviceGeneration && load == _loadGeneration)
        {
            _loading = false;
        }
    }

    private void ResetServiceStateIfChanged()
    {
        if (string.Equals(_loadedServiceName, ServiceName, StringComparison.OrdinalIgnoreCase)) return;

        _loadedServiceName = ServiceName;
        _serviceGeneration++;
        _service = null;
        _states = [];
        _readFailure = null;
        _settings = ServiceSettingsView.Unbound(ServiceName, "Loading…");
        _configResult = null;
        _savingProtocols = false;
        _savingAccess = false;
        _folderUnsaved = new();
        _metadataUnsaved = new();
        _copiedEndpoint = null;
        _customReadRoleInput = string.Empty;
        _customWriteRoleInput = string.Empty;
    }

    private async Task LoadSettingsAsync(string serviceName, int generation, ServiceSettingsView? expected = null)
    {
        var request = ++_settingsGeneration;
        var settings = await ServiceConfig.GetSettingsAsync(serviceName);
        if (generation != _serviceGeneration || request != _settingsGeneration)
        {
            return;
        }

        ApplySettings(settings, expected);

        if (settings.Bound && _catalogRoleNames.Count == 0)
        {
            await LoadCatalogRolesSafelyAsync(generation);
        }
    }

    private async Task LoadCatalogRolesSafelyAsync(int generation)
    {
        var accessClient = Services.GetService<IAdminAccessClient>();
        if (accessClient is null) return;

        try
        {
            var result = await accessClient.ListRolesAsync();
            if (generation == _serviceGeneration && result.Succeeded)
            {
                _catalogRoleNames = result.Roles
                    .Select(r => r.Name)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(r => r, StringComparer.OrdinalIgnoreCase)
                    .ToArray();
            }
        }
        catch
        {
            // Role picker degrades gracefully to custom role tags if roles cannot be read.
        }
    }

    private void ApplySettings(ServiceSettingsView settings, ServiceSettingsView? expected)
    {
        if (expected is null || _selectedProtocols.SetEquals(expected.EnabledProtocols))
        {
            _selectedProtocols.Clear();
            _selectedProtocols.UnionWith(settings.EnabledProtocols);
        }

        if (expected is null || _allowAnonymous == expected.AllowAnonymous)
        {
            _allowAnonymous = settings.AllowAnonymous;
        }
        if (expected is null || _allowAnonymousWrite == expected.AllowAnonymousWrite)
        {
            _allowAnonymousWrite = settings.AllowAnonymousWrite;
        }
        if (expected is null || SelectedReadRoles.SetEquals(expected.AllowedRoles))
        {
            SelectedReadRoles.Clear();
            SelectedReadRoles.UnionWith(settings.AllowedRoles);
        }
        if (expected is null || SelectedWriteRoles.SetEquals(expected.AllowedWriteRoles))
        {
            SelectedWriteRoles.Clear();
            SelectedWriteRoles.UnionWith(settings.AllowedWriteRoles);
        }

        _settings = settings;
        _availableProtocols = settings.AvailableProtocols.Count > 0
            ? settings.AvailableProtocols
            : FallbackProtocols;
    }

    private static string RuntimeSettingScope(OperateRuntimeSetting setting) =>
        setting.Name.StartsWith("mapServer.", StringComparison.OrdinalIgnoreCase) ? "Compatibility default" : setting.ApplyScope;

    private void ToggleProtocol(string protocol, bool enabled)
    {
        if (enabled)
        {
            _selectedProtocols.Add(protocol);
        }
        else
        {
            _selectedProtocols.Remove(protocol);
        }

        _configResult = null;
    }

    private void ToggleReadRole(string roleName, ChangeEventArgs e)
    {
        var isChecked = e.Value is bool b ? b : string.Equals(e.Value?.ToString(), "true", StringComparison.OrdinalIgnoreCase);
        if (isChecked) SelectedReadRoles.Add(roleName);
        else SelectedReadRoles.Remove(roleName);
        _configResult = null;
    }

    private void RemoveReadRole(string roleName)
    {
        SelectedReadRoles.Remove(roleName);
        _configResult = null;
    }

    private void AddCustomReadRole()
    {
        foreach (var role in ParseRoles(_customReadRoleInput))
        {
            SelectedReadRoles.Add(role);
        }
        _customReadRoleInput = string.Empty;
        _configResult = null;
    }

    private void ToggleWriteRole(string roleName, ChangeEventArgs e)
    {
        var isChecked = e.Value is bool b ? b : string.Equals(e.Value?.ToString(), "true", StringComparison.OrdinalIgnoreCase);
        if (isChecked) SelectedWriteRoles.Add(roleName);
        else SelectedWriteRoles.Remove(roleName);
        _configResult = null;
    }

    private void RemoveWriteRole(string roleName)
    {
        SelectedWriteRoles.Remove(roleName);
        _configResult = null;
    }

    private void AddCustomWriteRole()
    {
        foreach (var role in ParseRoles(_customWriteRoleInput))
        {
            SelectedWriteRoles.Add(role);
        }
        _customWriteRoleInput = string.Empty;
        _configResult = null;
    }

    private static string[] ParseRoles(string? raw) =>
        (raw ?? string.Empty)
            .Split([',', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

    private async Task CopyEndpointUrlAsync(string endpointName, string url)
    {
        if (await CopyTextAsync(url))
        {
            _copiedEndpoint = endpointName;
            Notifications.Success($"Copied {endpointName} endpoint URL.");
            return;
        }

        _copiedEndpoint = null;
        Notifications.Warning($"The browser did not allow copying. Select and copy the {endpointName} URL yourself: {url}");
    }

    private async Task<bool> CopyTextAsync(string text)
    {
        if (Services.GetService<IJSRuntime>() is not { } js) return false;
        try
        {
            await using var clipboard = await js.InvokeAsync<IJSObjectReference>("import", ConsoleCopyButton.ClipboardModulePath);
            return await clipboard.InvokeAsync<bool>("copyText", text);
        }
        catch (Exception exception) when (exception is JSException or JSDisconnectedException or InvalidOperationException or TaskCanceledException)
        {
            return false;
        }
    }

    private Task SaveProtocolsAsync()
    {
        if (_savingProtocols || _savingAccess)
        {
            return Task.CompletedTask;
        }

        var serviceName = ServiceName;
        var generation = _serviceGeneration;
        var protocols = _selectedProtocols.ToArray();
        var expected = _settings with { EnabledProtocols = protocols };
        _configResult = null;
        return Notifications.RunGuardedAsync(
            async () =>
            {
                var result = await ServiceConfig.UpdateProtocolsAsync(new ServiceProtocolsCommand
                {
                    ServiceName = serviceName,
                    EnabledProtocols = protocols
                });
                if (generation != _serviceGeneration)
                {
                    return;
                }

                _configResult = result;
                if (result.Succeeded)
                {
                    await LoadSettingsAsync(serviceName, generation, expected);
                }
            },
            setBusy: busy =>
            {
                if (generation == _serviceGeneration)
                {
                    _savingProtocols = busy;
                    StateHasChanged();
                }
            },
            failureMessage: "Couldn't save protocols");
    }

    private Task RequestSaveAccessAsync()
    {
        if (_savingProtocols || _savingAccess)
        {
            return Task.CompletedTask;
        }

        if (_allowAnonymousWrite && !_settings.AllowAnonymousWrite && _accessConfirm is not null)
        {
            _accessConfirm.Open(
                "Allow anonymous write access?",
                SaveAccessAsync,
                body: $"Unauthenticated visitors will be able to add, modify, or delete features in {ServiceName}. Confirm only if this service is intentionally open for public writes.",
                confirmLabel: "Allow anonymous write",
                cancelLabel: "Cancel");
            return Task.CompletedTask;
        }

        return SaveAccessAsync();
    }

    private Task SaveAccessAsync()
    {
        if (_savingProtocols || _savingAccess)
        {
            return Task.CompletedTask;
        }

        var serviceName = ServiceName;
        var generation = _serviceGeneration;
        var command = new ServiceAccessPolicyCommand
        {
            ServiceName = serviceName,
            AllowAnonymous = _allowAnonymous,
            AllowAnonymousWrite = _allowAnonymousWrite,
            AllowedRoles = SelectedReadRoles.OrderBy(r => r, StringComparer.OrdinalIgnoreCase).ToArray(),
            AllowedWriteRoles = SelectedWriteRoles.OrderBy(r => r, StringComparer.OrdinalIgnoreCase).ToArray()
        };
        var expected = _settings with
        {
            AllowAnonymous = _allowAnonymous,
            AllowAnonymousWrite = _allowAnonymousWrite,
            AllowedRoles = command.AllowedRoles,
            AllowedWriteRoles = command.AllowedWriteRoles
        };
        _configResult = null;
        return Notifications.RunGuardedAsync(
            async () =>
            {
                var result = await ServiceConfig.UpdateAccessPolicyAsync(command);
                if (generation != _serviceGeneration)
                {
                    return;
                }

                _configResult = result;
                if (result.Succeeded)
                {
                    await LoadSettingsAsync(serviceName, generation, expected);
                }
            },
            setBusy: busy =>
            {
                if (generation == _serviceGeneration)
                {
                    _savingAccess = busy;
                    StateHasChanged();
                }
            },
            failureMessage: "Couldn't save access policy");
    }
}
