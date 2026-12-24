using Honua.Console.Shell.Models;
using Microsoft.AspNetCore.Components;

namespace Honua.Console.Shell.Components.Operate;

public partial class ApiKeyPermissionBuilder
{
    private sealed record GrantDescriptor(string Code, string Description)
    {
        public string? StandardKeyDescription { get; init; }
    }

    private static readonly IReadOnlyList<GrantDescriptor> StandardGrants =
    [
        new("admin:read", "View server settings, services, layers, connections, users, and API keys."),
        new("admin:write", "Create, change, and delete layers, services, connections, server settings, and data security policies. Does not manage users, roles, sign-in providers, or API keys.")
        {
            StandardKeyDescription = "Reads and edits the data of every service.",
        },
        new("admin:approve", "Approve or reject pending operational proposals."),
        new("admin:*", "Full administrator access including users, roles, OIDC, and API keys."),
        new("ops:read", "View operational health, metrics, and findings."),
        new("ops:propose", "Submit governed operational proposals for approval."),
        new("ops:*", "Full operations read and proposal access."),
    ];

    // The agent grant the server adds to every agent key turns each admin:write change into a proposal for human approval.
    private static readonly IReadOnlyList<string> AgentPresetGrants = ["read:*", "admin:write"];

    [Parameter] public IReadOnlyList<string> Permissions { get; set; } = [];
    [Parameter] public EventCallback<IReadOnlyList<string>> PermissionsChanged { get; set; }
    [Parameter] public string KeyKind { get; set; } = "standard";
    [Parameter] public EventCallback<string> KeyKindChanged { get; set; }
    [Parameter] public IReadOnlyList<OperateServiceDetail> Services { get; set; } = [];
    [Parameter] public bool Disabled { get; set; }

    private string _scopeAction = "read";
    private string _scopeServiceSelection = "*";
    private string _customService = string.Empty;
    private string _scopeLayerSelection = "*";
    private string _customLayer = string.Empty;
    private string _scopeProcess = string.Empty;
    private string? _scopeError;

    private string _rawPermissionsText = string.Empty;

    protected override void OnParametersSet()
    {
        if (!ParseRawPermissions(_rawPermissionsText).SequenceEqual(Permissions, StringComparer.OrdinalIgnoreCase))
        {
            _rawPermissionsText = string.Join(", ", Permissions);
        }
    }

    private IReadOnlyList<OperateServiceLayer> SelectedServiceLayers
    {
        get
        {
            if (string.IsNullOrWhiteSpace(_scopeServiceSelection) || _scopeServiceSelection is "*" or "__custom__")
            {
                return [];
            }

            var match = Services.FirstOrDefault(s =>
                string.Equals(s.Name, _scopeServiceSelection, StringComparison.OrdinalIgnoreCase));
            return match?.Layers ?? [];
        }
    }

    private bool HasPermission(string code) =>
        Permissions.Any(p => string.Equals(p, code, StringComparison.OrdinalIgnoreCase));

    private string DescriptionOf(GrantDescriptor grant) =>
        grant.StandardKeyDescription is { } addition && !string.Equals(KeyKind, "agent", StringComparison.OrdinalIgnoreCase)
            ? $"{grant.Description} {addition}"
            : grant.Description;

    private async Task ApplyPresetAsync(IReadOnlyList<string> grants, string kind)
    {
        _scopeError = null;
        await PermissionsChanged.InvokeAsync(grants);
        if (!string.Equals(KeyKind, kind, StringComparison.OrdinalIgnoreCase))
        {
            await KeyKindChanged.InvokeAsync(kind);
        }
    }

    private async Task ApplyServiceEditorPresetAsync()
    {
        _scopeError = null;
        _scopeAction = "write";
        if (Services.Count > 0)
        {
            var svc = Services[0];
            _scopeServiceSelection = svc.Name;
            _scopeLayerSelection = svc.Layers.Count > 0 ? svc.Layers[0].Name : string.Empty;
            var writeGrant = svc.Layers.Count > 0
                ? $"write:{svc.Name}/{svc.Layers[0].Name}"
                : $"write:{svc.Name}";
            await ApplyPresetAsync([$"read:{svc.Name}/*", writeGrant], "standard");
        }
        else
        {
            _scopeServiceSelection = "__custom__";
            _scopeLayerSelection = string.Empty;
            _scopeError = "Select or enter a target service name below and click + Add scope to grant write access (wildcards are not allowed on write grants).";
        }
    }

    private Task TogglePermissionAsync(string code, ChangeEventArgs args)
    {
        _scopeError = null;
        var next = Permissions
            .Where(p => !string.Equals(p, code, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (args.Value is bool enabled && enabled)
        {
            next.Add(code);
        }

        return PermissionsChanged.InvokeAsync(next);
    }

    private Task RemovePermissionAsync(string code)
    {
        _scopeError = null;
        var next = Permissions
            .Where(p => !string.Equals(p, code, StringComparison.OrdinalIgnoreCase))
            .ToList();
        return PermissionsChanged.InvokeAsync(next);
    }

    private void OnScopeActionChanged(ChangeEventArgs args)
    {
        _scopeAction = args.Value?.ToString() ?? "read";
        _scopeError = null;
        if (_scopeAction != "read" && _scopeServiceSelection == "*")
        {
            _scopeServiceSelection = Services.Count > 0 ? Services[0].Name : "__custom__";
        }

        if (_scopeAction == "read") _scopeLayerSelection = "*";
        else if (_scopeAction == "write") _scopeLayerSelection = string.Empty;
    }

    private void OnScopeServiceChanged(ChangeEventArgs args)
    {
        _scopeServiceSelection = args.Value?.ToString() ?? "*";
        _scopeError = null;
        _scopeLayerSelection = _scopeAction == "read" ? "*" : string.Empty;
    }

    private void OnScopeLayerChanged(ChangeEventArgs args)
    {
        _scopeLayerSelection = args.Value?.ToString() ?? string.Empty;
        _scopeError = null;
    }

    private Task AddScopeAsync()
    {
        _scopeError = null;
        var service = _scopeServiceSelection == "__custom__" ? _customService.Trim() : _scopeServiceSelection.Trim();
        if (string.IsNullOrWhiteSpace(service))
        {
            _scopeError = "Enter or select a service name.";
            return Task.CompletedTask;
        }

        var grant = BuildResourceGrant(service);
        if (grant is null)
        {
            return Task.CompletedTask;
        }

        var next = Permissions.ToList();
        if (!next.Any(p => string.Equals(p, grant, StringComparison.OrdinalIgnoreCase)))
        {
            next.Add(grant);
        }

        return PermissionsChanged.InvokeAsync(next);
    }

    private string? BuildResourceGrant(string service) => _scopeAction switch
    {
        "read" => BuildReadGrant(service),
        "write" => BuildWriteGrant(service),
        _ => BuildExecuteGrant(service),
    };

    private string BuildReadGrant(string service)
    {
        if (service == "*") return "read:*";
        var layer = _scopeLayerSelection == "__custom__" ? _customLayer.Trim() : _scopeLayerSelection.Trim();
        return string.IsNullOrWhiteSpace(layer) ? $"read:{service}" : $"read:{service}/{layer}";
    }

    private string? BuildWriteGrant(string service)
    {
        var layer = _scopeLayerSelection == "__custom__" ? _customLayer.Trim() : _scopeLayerSelection.Trim();
        if (service.Contains('*', StringComparison.Ordinal) || layer.Contains('*', StringComparison.Ordinal))
        {
            _scopeError = "Wildcards (*) are not allowed on write grants. Choose an explicit service and optional layer.";
            return null;
        }

        return string.IsNullOrWhiteSpace(layer) ? $"write:{service}" : $"write:{service}/{layer}";
    }

    private string? BuildExecuteGrant(string service)
    {
        var process = _scopeProcess.Trim();
        if (string.IsNullOrWhiteSpace(process))
        {
            _scopeError = "Enter an exact process ID for execute grants.";
            return null;
        }

        if (service.Contains('*', StringComparison.Ordinal) || process.Contains('*', StringComparison.Ordinal))
        {
            _scopeError = "Wildcards (*) are not allowed on execute grants.";
            return null;
        }

        return $"execute:{service}/{process}";
    }

    // Applied on every keystroke so the selected-permission list has settled before the submit
    // button is clicked; a blur-time update would shift the button away from the pointer.
    private Task OnRawPermissionsInputAsync(ChangeEventArgs args)
    {
        _scopeError = null;
        _rawPermissionsText = args.Value?.ToString() ?? string.Empty;
        return PermissionsChanged.InvokeAsync(ParseRawPermissions(_rawPermissionsText));
    }

    private static string[] ParseRawPermissions(string raw) => raw
        .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToArray();
}
