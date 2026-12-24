using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;

namespace Honua.Console.Shell.Pages;

public partial class OperateDataSecurityPage
{
    private string _maskRoleSelection = "*";
    private string _maskCustomRole = string.Empty;
    private string _maskServiceSelection = "*";
    private string _maskCustomService = string.Empty;
    private string _maskLayerSelection = "*";
    private string _maskCustomLayer = string.Empty;
    private IReadOnlyList<ConsoleLayerField> _maskLayerFields = [];
    private string _maskAttributeSelection = string.Empty;
    private string _maskCustomAttribute = string.Empty;
    private string _maskDescription = string.Empty;

    private async Task OnMaskServiceChangedAsync(ChangeEventArgs args)
    {
        _maskServiceSelection = args.Value?.ToString() ?? "*";
        _maskLayerSelection = "*";
        _maskLayerFields = [];
        _maskAttributeSelection = string.Empty;
        await Task.CompletedTask;
    }

    private async Task OnMaskLayerChangedAsync(ChangeEventArgs args)
    {
        var (service, layer) = (_maskServiceSelection, args.Value?.ToString() ?? "*");
        _maskLayerSelection = layer;
        _maskAttributeSelection = string.Empty;
        _maskLayerFields = [];
        var fields = await LoadFieldsForSelectionAsync(service, layer);
        if (_maskServiceSelection == service && _maskLayerSelection == layer) _maskLayerFields = fields;
    }

    private async Task CreateMaskAsync()
    {
        if (_client is null || _busy) return;
        if (MaskRequestFromForm() is not { } request)
        {
            _issue = new("Invalid request", "Field-mask policies", "Role, Service, Layer, and Field to mask are required.");
            return;
        }

        if (await ReadAgainAsync(_client.ListFieldMaskPoliciesAsync()) is not { } policies) return;
        _maskPolicies = policies;
        var add = EventCallback.Factory.Create(this, () => AddMaskAsync(_client, request));
        _confirm?.Open(
            $"Add a mask on {request.Attribute} for {request.Role} on {request.Service}/{request.Layer}?",
            () => add.InvokeAsync(),
            ReadPolicyRules.Adding(request, policies.Select(ReadPolicyLabel.Of)),
            confirmLabel: "Add field-mask policy");
    }

    private async Task AddMaskAsync(IHonuaAdminOperateClient client, CreateAdminFieldMaskPolicyRequest request)
    {
        if (_busy) return;
        _busy = true;
        _issue = null;
        _statusMessage = null;
        try
        {
            var result = await client.CreateFieldMaskPolicyAsync(request);
            _issue = result.Issue;
            if (result.Issue is null && result.Data is { } created)
            {
                _maskPolicies = [created, .. _maskPolicies];
                _maskCustomAttribute = _maskDescription = string.Empty;
                _maskAttributeSelection = string.Empty;
                _statusMessage = $"Added field-mask policy hiding '{created.Attribute}' for role '{created.Role}'.";
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private CreateAdminFieldMaskPolicyRequest? MaskRequestFromForm()
    {
        var role = ResolveChoice(_maskRoleSelection, _maskCustomRole);
        var service = ResolveChoice(_maskServiceSelection, _maskCustomService);
        var layer = ResolveChoice(_maskLayerSelection, _maskCustomLayer);
        var attribute = _maskLayerFields.Count > 0 && _maskAttributeSelection != "__custom__"
            ? _maskAttributeSelection.Trim()
            : _maskCustomAttribute.Trim();
        if (new[] { role, service, layer, attribute }.Any(string.IsNullOrWhiteSpace))
        {
            return null;
        }

        return new CreateAdminFieldMaskPolicyRequest
        {
            Role = role,
            Service = service,
            Layer = layer,
            Attribute = attribute,
            Description = TrimmedOrNull(_maskDescription),
        };
    }

    private async Task ConfirmDeleteMaskAsync(AdminFieldMaskPolicyResponse policy)
    {
        if (_client is null || _busy) return;
        if (await ReadAgainAsync(_client.ListFieldMaskPoliciesAsync()) is not { } policies) return;
        _maskPolicies = policies;
        var del = EventCallback.Factory.Create(this, () => DeleteMaskAsync(policy));
        _confirm?.Open(
            $"Delete the mask on {policy.Attribute} for {policy.Role} on {policy.Service}/{policy.Layer}?",
            () => del.InvokeAsync(),
            ReadPolicyRules.ChangingFields(policy.Layer, policies.Where(other => other.PolicyId != policy.PolicyId).Select(ReadPolicyLabel.Of)),
            confirmLabel: "Delete policy");
    }

    private async Task DeleteMaskAsync(AdminFieldMaskPolicyResponse policy)
    {
        if (_client is null || _busy) return;
        _busy = true;
        _issue = null;
        _statusMessage = null;
        try
        {
            var result = await _client.DeleteFieldMaskPolicyAsync(policy.PolicyId);
            _issue = result.Issue;
            if (result.Issue is null)
            {
                _maskPolicies = _maskPolicies.Where(p => p.PolicyId != policy.PolicyId).ToArray();
                _statusMessage = $"Deleted field-mask policy for '{policy.Attribute}'.";
            }
        }
        finally
        {
            _busy = false;
        }
    }
}
