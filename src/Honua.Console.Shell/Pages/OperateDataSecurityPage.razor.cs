using Honua.Console.Contracts;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Pages;

public partial class OperateDataSecurityPage
{
    private IHonuaAdminOperateClient? _client;
    private IOperateTransitionDataSource? _operateData;
    private IConsoleLayerFieldsOperation? _layerFields;
    private ConsoleConfirmDialog? _confirm;

    private string _activeTab = "rls";
    private IReadOnlyList<AdminRlsPolicyResponse> _rlsPolicies = [];
    private IReadOnlyList<AdminFieldMaskPolicyResponse> _maskPolicies = [];
    private IReadOnlyList<OperateServiceDetail> _services = [];
    private IReadOnlyList<string> _roles = [];

    private HonuaAdminEndpointIssue? _readIssue;
    private HonuaAdminEndpointIssue? _issue;
    private string? _statusMessage;
    private bool _loading;
    private bool _busy;

    // RLS form state
    private string _rlsRoleSelection = "*";
    private string _rlsCustomRole = string.Empty;
    private string _rlsServiceSelection = "*";
    private string _rlsCustomService = string.Empty;
    private string _rlsLayerSelection = "*";
    private string _rlsCustomLayer = string.Empty;
    private IReadOnlyList<ConsoleLayerField> _rlsLayerFields = [];
    private string _rlsAttributeSelection = string.Empty;
    private string _rlsCustomAttribute = string.Empty;
    private string _rlsClaimType = "department";
    private string _rlsComparison = "in";
    private string _rlsFilterExpression = string.Empty;
    private string _rlsAreaGeometry = string.Empty;
    private string _rlsDescription = string.Empty;

    protected override async Task OnInitializedAsync()
    {
        _client = Services.GetService<IHonuaAdminOperateClient>();
        _operateData = Services.GetService<IOperateTransitionDataSource>();
        _layerFields = Services.GetService<IConsoleLayerFieldsOperation>();
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        if (_client is null)
        {
            _readIssue = new("Unsupported", "Data security", "No Honua server connection is configured for data security policies.");
            return;
        }

        _loading = _busy = true;
        _readIssue = _issue = null;
        try
        {
            await LoadPoliciesAndRolesAsync(_client);
            await LoadCatalogServicesAsync();
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            _readIssue = new("Unavailable", "Data security", "The server could not be reached. Try refreshing.");
        }
        finally
        {
            _loading = _busy = false;
        }
    }

    private async Task LoadPoliciesAndRolesAsync(IHonuaAdminOperateClient client)
    {
        var rlsTask = client.ListRlsPoliciesAsync();
        var maskTask = client.ListFieldMaskPoliciesAsync();
        var rolesTask = client.ListSecurityRolesAsync();
        await Task.WhenAll(rlsTask, maskTask, rolesTask);

        var rlsResult = await rlsTask;
        var maskResult = await maskTask;
        _readIssue = rlsResult.Issue ?? maskResult.Issue;
        _rlsPolicies = rlsResult.Data ?? [];
        _maskPolicies = maskResult.Data ?? [];
        _roles = (await rolesTask).Data is { } roles ? DistinctRoleNames(roles) : [];
    }

    private static string[] DistinctRoleNames(IEnumerable<AdminSecurityRoleSummary> roles) => roles
        .Select(role => role.Name)
        .Where(name => !string.IsNullOrWhiteSpace(name))
        .Select(name => name!)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
        .ToArray();

    // Without the catalog the Service and Layer pickers fall back to wildcard or custom entry.
    private async Task LoadCatalogServicesAsync()
    {
        if (_operateData is null) return;
        try
        {
            _services = (await _operateData.GetServicesViewAsync()).Services;
        }
        catch (Exception)
        {
            _services = [];
        }
    }

    private IReadOnlyList<OperateServiceLayer> LayersForService(string serviceSelection)
    {
        if (string.IsNullOrWhiteSpace(serviceSelection) || serviceSelection is "*" or "__custom__")
        {
            return [];
        }

        return _services.FirstOrDefault(s =>
            string.Equals(s.Name, serviceSelection, StringComparison.OrdinalIgnoreCase))?.Layers ?? [];
    }

    private async Task OnRlsServiceChangedAsync(ChangeEventArgs args)
    {
        _rlsServiceSelection = args.Value?.ToString() ?? "*";
        _rlsLayerSelection = "*";
        _rlsLayerFields = [];
        _rlsAttributeSelection = string.Empty;
        await Task.CompletedTask;
    }

    private async Task OnRlsLayerChangedAsync(ChangeEventArgs args)
    {
        var (service, layer) = (_rlsServiceSelection, args.Value?.ToString() ?? "*");
        _rlsLayerSelection = layer;
        _rlsAttributeSelection = string.Empty;
        _rlsLayerFields = [];
        var fields = await LoadFieldsForSelectionAsync(service, layer);
        if (_rlsServiceSelection == service && _rlsLayerSelection == layer) _rlsLayerFields = fields;
    }

    private async Task<IReadOnlyList<ConsoleLayerField>> LoadFieldsForSelectionAsync(string serviceName, string layerName)
    {
        if (_layerFields is null || serviceName is "*" or "__custom__" || layerName is "*" or "__custom__")
        {
            return [];
        }

        var layer = LayersForService(serviceName).FirstOrDefault(l =>
            string.Equals(l.Name, layerName, StringComparison.OrdinalIgnoreCase));
        if (layer is null) return [];

        try
        {
            var loaded = await _layerFields.GetFieldsAsync(layer.LayerId);
            return loaded.Bound ? loaded.Fields : [];
        }
        catch
        {
            return [];
        }
    }

    private async Task CreateRlsAsync()
    {
        if (_client is null || _busy) return;
        if (RlsRequestFromForm() is not { } request)
        {
            _issue = new("Invalid request", "RLS policies", "Role, Service, Layer, Attribute, and Claim Type are required.");
            return;
        }

        if (await ReadAgainAsync(_client.ListRlsPoliciesAsync()) is not { } policies) return;
        _rlsPolicies = policies;
        var add = EventCallback.Factory.Create(this, () => AddRlsAsync(_client, request));
        _confirm?.Open(
            $"Add a row policy for {request.Role} on {request.Service}/{request.Layer}?",
            () => add.InvokeAsync(),
            ReadPolicyRules.Adding(request, policies.Select(ReadPolicyLabel.Of)),
            confirmLabel: "Add RLS policy");
    }

    // The confirmation lists the policies that are stored at that moment.
    private async Task<T[]?> ReadAgainAsync<T>(Task<HonuaAdminEndpointResult<T[]>> read)
    {
        _busy = true;
        _issue = null;
        _statusMessage = null;
        try
        {
            var result = await read;
            if (result is { Issue: null, Data: { } policies }) return policies;
            _issue = new("Not saved", "Data security", $"The current policies could not be read, so nothing was changed. {result.Issue?.Detail}".TrimEnd());
            return null;
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task AddRlsAsync(IHonuaAdminOperateClient client, CreateAdminRlsPolicyRequest request)
    {
        if (_busy) return;
        _busy = true;
        _issue = null;
        _statusMessage = null;
        try
        {
            var result = await client.CreateRlsPolicyAsync(request);
            _issue = result.Issue;
            if (result.Issue is null && result.Data is { } created)
            {
                _rlsPolicies = [created, .. _rlsPolicies];
                _rlsCustomAttribute = _rlsFilterExpression = _rlsAreaGeometry = _rlsDescription = string.Empty;
                _rlsAttributeSelection = string.Empty;
                _statusMessage = $"Added RLS policy on {created.Service}/{created.Layer} for role '{created.Role}'.";
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private CreateAdminRlsPolicyRequest? RlsRequestFromForm()
    {
        var role = ResolveChoice(_rlsRoleSelection, _rlsCustomRole);
        var service = ResolveChoice(_rlsServiceSelection, _rlsCustomService);
        var layer = ResolveChoice(_rlsLayerSelection, _rlsCustomLayer);
        var attribute = _rlsLayerFields.Count > 0 && _rlsAttributeSelection != "__custom__"
            ? _rlsAttributeSelection.Trim()
            : _rlsCustomAttribute.Trim();
        if (new[] { role, service, layer, attribute, _rlsClaimType }.Any(string.IsNullOrWhiteSpace))
        {
            return null;
        }

        return new CreateAdminRlsPolicyRequest
        {
            Role = role,
            Service = service,
            Layer = layer,
            Attribute = attribute,
            ClaimType = _rlsClaimType.Trim(),
            Comparison = _rlsComparison,
            FilterExpression = TrimmedOrNull(_rlsFilterExpression),
            AreaGeometry = TrimmedOrNull(_rlsAreaGeometry),
            Description = TrimmedOrNull(_rlsDescription),
        };
    }

    private static string? TrimmedOrNull(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private async Task ConfirmDeleteRlsAsync(AdminRlsPolicyResponse policy)
    {
        if (_client is null || _busy) return;
        if (await ReadAgainAsync(_client.ListRlsPoliciesAsync()) is not { } policies) return;
        _rlsPolicies = policies;
        var del = EventCallback.Factory.Create(this, () => DeleteRlsAsync(policy));
        _confirm?.Open(
            $"Delete the RLS policy for {policy.Role} on {policy.Service}/{policy.Layer} ({policy.Attribute})?",
            () => del.InvokeAsync(),
            ReadPolicyRules.ChangingRows(policy.Layer, policies.Where(other => other.PolicyId != policy.PolicyId).Select(ReadPolicyLabel.Of)),
            confirmLabel: "Delete policy");
    }

    private async Task DeleteRlsAsync(AdminRlsPolicyResponse policy)
    {
        if (_client is null || _busy) return;
        _busy = true;
        _issue = null;
        _statusMessage = null;
        try
        {
            var result = await _client.DeleteRlsPolicyAsync(policy.PolicyId);
            _issue = result.Issue;
            if (result.Issue is null)
            {
                _rlsPolicies = _rlsPolicies.Where(p => p.PolicyId != policy.PolicyId).ToArray();
                _statusMessage = $"Deleted RLS policy for '{policy.Role}'.";
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private static string ResolveChoice(string selection, string custom) =>
        selection == "__custom__" ? custom.Trim() : selection.Trim();

    private static OperateSectionStatus MapStatus(HonuaAdminEndpointIssue issue) => issue.State switch
    {
        "Missing permission" => OperateSectionStatus.Forbidden,
        _ when Enum.TryParse<OperateSectionStatus>(issue.State, out var parsed) => parsed,
        _ => OperateSectionStatus.Unavailable,
    };
}
