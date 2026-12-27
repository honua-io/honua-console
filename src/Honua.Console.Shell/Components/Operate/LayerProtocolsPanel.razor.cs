using System.Net;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

namespace Honua.Console.Shell.Components.Operate;

public partial class LayerProtocolsPanel : IDisposable
{
    [Inject] private IServiceProvider ServiceProvider { get; set; } = default!;

    [Parameter, EditorRequired]
    public IReadOnlyList<OperateLayerExposure> Exposures { get; set; } = [];

    [Parameter]
    public EventCallback<int> UnsavedCountChanged { get; set; }

    [Parameter]
    public EventCallback<int> PendingCountChanged { get; set; }

    private IHonuaLayerProtocolsClient? Client =>
        ServiceProvider.GetService<IHonuaLayerProtocolsClient>()
        ?? ServiceProvider.GetService<IHonuaAdminOperateClient>() as IHonuaLayerProtocolsClient;

    private ConsoleConfirmDialog? _confirmDialog;
    private ElementReference _feedbackRef;
    private IReadOnlyList<OperateLayerExposure> _serviceExposures = [];
    private string _selectedExposureKey = string.Empty;
    private string? _loadedKey;
    private long _generation;
    private bool _loading;
    private bool _saving;
    private bool _needsReload;
    private bool _disposed;
    private string? _loadError;
    private string? _errorState;
    private string? _errorMessage;
    private string? _successMessage;

    private IReadOnlyList<string> _serviceProtocols = [];
    private IReadOnlyList<string> _inactiveDisabled = [];
    private HashSet<string> _disabledBaseline = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _disabledDraft = new(StringComparer.OrdinalIgnoreCase);
    private int _lastReportedUnsaved = -1;
    private int _lastReportedPending = -1;

    private int ChangedCount =>
        _disabledBaseline.Count(protocol => !_disabledDraft.Contains(protocol))
        + _disabledDraft.Count(protocol => !_disabledBaseline.Contains(protocol));

    private int BaselineEnabledCount => _serviceProtocols.Count(protocol => !_disabledBaseline.Contains(protocol));

    private int EffectiveDraftCount => _serviceProtocols.Count(protocol => !_disabledDraft.Contains(protocol));

    private bool WillDisableAllProtocols =>
        _serviceProtocols.Count > 0 && EffectiveDraftCount == 0;

    private bool CanSave => !_loading && !_saving && !_needsReload && ChangedCount > 0 && _loadError is null;

    protected override async Task OnParametersSetAsync()
    {
        var nextExposures = Exposures
            .Where(static exposure => exposure.Layer.ServiceLayerIndex is not null
                && !string.IsNullOrWhiteSpace(exposure.Service.Name))
            .OrderBy(static exposure => exposure.Service.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(static exposure => exposure.Layer.ServiceLayerIndex!.Value.Value)
            .ToArray();

        var key = BuildExposuresKey(nextExposures);
        if (string.Equals(_loadedKey, key, StringComparison.Ordinal))
        {
            return;
        }

        _loadedKey = key;
        _serviceExposures = nextExposures;
        _selectedExposureKey = nextExposures.Length > 0 ? ExposureKey(nextExposures[0]) : string.Empty;
        await LoadSelectedExposureAsync();
    }

    private OperateLayerExposure? SelectedExposure =>
        _serviceExposures.FirstOrDefault(exposure =>
            string.Equals(ExposureKey(exposure), _selectedExposureKey, StringComparison.OrdinalIgnoreCase));

    private Task OnServiceChangedAsync(ChangeEventArgs args)
    {
        var nextKey = args.Value?.ToString() ?? string.Empty;
        if (_saving || string.Equals(_selectedExposureKey, nextKey, StringComparison.OrdinalIgnoreCase))
        {
            return Task.CompletedTask;
        }

        if (ChangedCount > 0 && _confirmDialog is not null)
        {
            var generation = _generation;
            _confirmDialog.Open(
                title: "Discard unsaved protocol changes?",
                onConfirm: () => generation == _generation ? SwitchExposureAsync(nextKey) : Task.CompletedTask,
                body: "Switching services discards your unsaved protocol overrides for the current layer.",
                confirmLabel: "Discard changes");
            return Task.CompletedTask;
        }

        return SwitchExposureAsync(nextKey);
    }

    private async Task SwitchExposureAsync(string nextKey)
    {
        _selectedExposureKey = nextKey;
        await LoadSelectedExposureAsync();
    }

    private Task ReloadAsync() => LoadSelectedExposureAsync();

    private void ResetExposureState()
    {
        ResetFeedback();
        _serviceProtocols = [];
        _inactiveDisabled = [];
        _disabledBaseline.Clear();
        _disabledDraft.Clear();
        _saving = false;
        _needsReload = false;
    }

    private async Task LoadSelectedExposureAsync()
    {
        var generation = ++_generation;
        ResetExposureState();
        if (Client is not { } client || SelectedExposure is not { Layer.ServiceLayerIndex: { } layerIndex } exposure)
        {
            _loading = false;
            await EmitCountsAsync();
            return;
        }

        _loading = true;
        await EmitCountsAsync();
        try
        {
            await FetchProtocolsAsync(client, generation, exposure);
        }
        finally
        {
            if (generation == _generation && !_disposed)
            {
                _loading = false;
                await EmitCountsAsync();
            }
        }
    }

    private async Task FetchProtocolsAsync(
        IHonuaLayerProtocolsClient client, long generation, OperateLayerExposure exposure)
    {
        var layerIndex = exposure.Layer.ServiceLayerIndex!.Value;
        try
        {
            var result = await client.GetLayerProtocolsAsync(exposure.Service.Name, layerIndex);
            if (generation != _generation || _disposed) return;

            if (result.Data is { } data) ApplyServerState(data);
            else _loadError = result.Issue?.Detail ?? "honua-server did not return protocol settings for this layer.";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (generation != _generation || _disposed) return;
            _loadError = $"Couldn't load protocols for this layer: {ex.Message}";
        }
    }

    private void ApplyServerState(HonuaAdminLayerProtocolsResponse data)
    {
        var serviceProtocols = PublishProtocolCatalog.InDisplayOrder(
            (data.ServiceProtocols ?? []).Where(static name => !string.IsNullOrWhiteSpace(name)));
        var serviceSet = serviceProtocols.ToHashSet(StringComparer.OrdinalIgnoreCase);

        _serviceProtocols = serviceProtocols;
        _disabledBaseline = new HashSet<string>(
            (data.DisabledProtocols ?? []).Where(static name => !string.IsNullOrWhiteSpace(name)),
            StringComparer.OrdinalIgnoreCase);
        _disabledDraft = new HashSet<string>(_disabledBaseline, StringComparer.OrdinalIgnoreCase);
        _inactiveDisabled = PublishProtocolCatalog.InDisplayOrder(
            _disabledBaseline.Where(protocol => !serviceSet.Contains(protocol)));
        _loadError = null;
        _needsReload = false;
    }

    private Task ToggleProtocolAsync(string protocol, ChangeEventArgs args)
    {
        ClearMessages();
        if (ParseBool(args.Value)) _disabledDraft.Remove(protocol);
        else _disabledDraft.Add(protocol);
        return EmitCountsAsync();
    }

    private Task ToggleInactiveOverrideAsync(string protocol, ChangeEventArgs args)
    {
        ClearMessages();
        if (ParseBool(args.Value)) _disabledDraft.Add(protocol);
        else _disabledDraft.Remove(protocol);
        return EmitCountsAsync();
    }

    private Task ResetAsync()
    {
        if (_saving) return Task.CompletedTask;
        _disabledDraft = new HashSet<string>(_disabledBaseline, StringComparer.OrdinalIgnoreCase);
        ClearMessages();
        return EmitCountsAsync();
    }

    private async Task SaveAsync()
    {
        if (!CanSave || Client is not { } client || SelectedExposure is not { Layer.ServiceLayerIndex: { } layerIndex } exposure)
        {
            return;
        }

        var generation = _generation;
        ClearMessages();
        _saving = true;
        await EmitCountsAsync();
        try
        {
            await SubmitProtocolUpdateAsync(client, generation, exposure);
        }
        finally
        {
            if (generation == _generation && !_disposed)
            {
                _saving = false;
                await EmitCountsAsync();
                await FocusFeedbackAsync();
            }
        }
    }

    private async Task SubmitProtocolUpdateAsync(
        IHonuaLayerProtocolsClient client, long generation, OperateLayerExposure exposure)
    {
        var layerIndex = exposure.Layer.ServiceLayerIndex!.Value;
        try
        {
            var disabledPayload = PublishProtocolCatalog.InDisplayOrder(_disabledDraft);
            var target = new HonuaAdminLayerProtocolsTarget(exposure.Service.Name, layerIndex);
            var result = await client.UpdateLayerProtocolsAsync(
                target, new HonuaAdminUpdateLayerProtocolsRequest { DisabledProtocols = disabledPayload });
            if (generation != _generation || _disposed) return;

            if (result.Data is { } updated)
            {
                ApplyServerState(updated);
                _successMessage = $"Saved protocol overrides for {exposure.Service.DisplayName}. "
                    + $"{EffectiveDraftCount} of {_serviceProtocols.Count} service protocol{(_serviceProtocols.Count == 1 ? string.Empty : "s")} enabled.";
                return;
            }

            ApplyWriteIssue(result.Issue);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (generation != _generation || _disposed) return;
            _errorState = "Not confirmed";
            _errorMessage = $"Couldn't save protocol overrides: {ex.Message}";
            _needsReload = true;
        }
    }

    private void ApplyWriteIssue(HonuaAdminEndpointIssue? issue)
    {
        var outcome = issue?.AsWriteOutcome();
        _errorState = outcome?.State ?? issue?.State ?? "Not saved";
        _errorMessage = outcome?.Detail
            ?? issue?.Detail
            ?? "honua-server did not accept the protocol overrides.";
        _needsReload = issue?.StatusCode == (int)HttpStatusCode.Conflict
            || outcome is null
            || outcome.LeavesChangeOpen;
    }

    private async Task FocusFeedbackAsync()
    {
        if (_errorMessage is null && _successMessage is null) return;
        try
        {
            await _feedbackRef.FocusAsync();
        }
        catch (Exception ex) when (ex is JSException or InvalidOperationException)
        {
            // Focus hint is best-effort when running without a live browser element.
        }
    }

    private void ResetFeedback()
    {
        _loadError = null;
        ClearMessages();
    }

    private void ClearMessages()
    {
        _errorState = null;
        _errorMessage = null;
        _successMessage = null;
    }

    private async Task EmitCountsAsync()
    {
        if (_disposed) return;
        var unsaved = ChangedCount;
        if (unsaved != _lastReportedUnsaved)
        {
            _lastReportedUnsaved = unsaved;
            if (UnsavedCountChanged.HasDelegate) await UnsavedCountChanged.InvokeAsync(unsaved);
        }

        var pending = (_loading || _saving) ? 1 : 0;
        if (pending != _lastReportedPending)
        {
            _lastReportedPending = pending;
            if (PendingCountChanged.HasDelegate) await PendingCountChanged.InvokeAsync(pending);
        }
    }

    private static string ExposureKey(OperateLayerExposure exposure) =>
        $"{exposure.Service.Name}::{exposure.Layer.ServiceLayerIndex?.Value}";

    private static string BuildExposuresKey(IReadOnlyList<OperateLayerExposure> exposures) =>
        string.Join('|', exposures.Select(static exposure =>
            $"{exposure.Layer.CanonicalResourceId}::{ExposureKey(exposure)}"));

    private static bool ParseBool(object? value) =>
        value is bool flag ? flag : string.Equals(value?.ToString(), "true", StringComparison.OrdinalIgnoreCase);

    public void Dispose()
    {
        _disposed = true;
        ++_generation;
    }
}
