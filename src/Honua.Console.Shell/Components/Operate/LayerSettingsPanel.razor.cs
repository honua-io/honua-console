using System.Globalization;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Components.Operate;

public partial class LayerSettingsPanel
{
    private const string CustomOptionValue = "__custom__";

    private bool V4Enabled => ServiceProvider.GetService<ConsoleV4Options>()?.Enabled == true;

    [Parameter, EditorRequired]
    public IReadOnlyList<OperateLayerExposure> Exposures { get; set; } = [];

    [Parameter]
    public IReadOnlyList<ConsoleLayerField>? Fields { get; set; }

    [Parameter]
    public EventCallback<int> UnsavedCountChanged { get; set; }

    [Parameter]
    public EventCallback<int> PendingCountChanged { get; set; }

    private OperateServiceLayer? Layer => Exposures.Count > 0 ? Exposures[0].Layer : null;

    private IReadOnlyList<OperateLayerExposure> _editableExposures = [];
    private IReadOnlyList<ConsoleLayerField> _availableFields = [];
    private ConsoleLayerSettingsSnapshot _snapshot = ConsoleLayerSettingsSnapshot.Unavailable();
    private LayerSettingsFormState _form = new();
    private LayerSettingsFormState _baseline = new();
    private bool _globalIdCustomMode;
    private string? _loadedLayerKey;
    private long _generation;
    private bool _loading;
    private bool _saving;
    private ConsoleSetLayerMetadataResult? _result;
    private int _lastReportedUnsaved = -1;
    private int _lastReportedPending = -1;

    private bool HasDateFields => _availableFields.Any(IsDateField);

    private IReadOnlyList<ConsoleLayerField> TimeFieldCandidates =>
        HasDateFields ? _availableFields.Where(IsDateField).ToArray() : _availableFields;

    private string GlobalIdSelectValue
    {
        get
        {
            if (_globalIdCustomMode) return CustomOptionValue;
            if (string.IsNullOrWhiteSpace(_form.GlobalIdField)) return string.Empty;
            return _availableFields.Any(f => string.Equals(f.Name, _form.GlobalIdField, StringComparison.Ordinal))
                ? _form.GlobalIdField
                : CustomOptionValue;
        }
    }

    private int ChangedFields => _form.CountChangesFrom(_baseline);

    protected override async Task OnParametersSetAsync()
    {
        var layerKey = Layer?.CanonicalResourceId;
        var nextEditable = Exposures
            .Where(exposure => exposure.Service.Serves(PublishProtocolCatalog.Protocols.FeatureServer)
                && exposure.Layer.ServiceLayerIndex is not null)
            .ToArray();

        if (Fields is { Count: > 0 })
        {
            _availableFields = Fields;
            SyncGlobalIdCustomMode();
        }

        if (string.Equals(_loadedLayerKey, layerKey, StringComparison.Ordinal))
        {
            _editableExposures = nextEditable;
            return;
        }

        await InitializeLayerAsync(layerKey, nextEditable);
    }

    private async Task InitializeLayerAsync(string? layerKey, OperateLayerExposure[] nextEditable)
    {
        _loadedLayerKey = layerKey;
        var generation = ++_generation;
        _editableExposures = nextEditable;
        _result = null;
        _saving = false;
        _globalIdCustomMode = false;
        _snapshot = ConsoleLayerSettingsSnapshot.Unavailable();

        var defaultService = _editableExposures.FirstOrDefault()?.Service.Name ?? string.Empty;
        _form = new LayerSettingsFormState { ServiceName = defaultService };
        _baseline = _form.Clone();

        if (Layer is null)
        {
            _availableFields = [];
            _loading = false;
            await ReportCountsAsync();
            return;
        }

        _loading = true;
        await ReportCountsAsync();
        await LoadLayerFieldsAndSettingsAsync(defaultService, generation);
    }

    private ConsoleLayerSettingsAddress AddressFor(string serviceName) => new(
        Layer!.LayerId,
        string.IsNullOrWhiteSpace(serviceName) ? null : serviceName,
        _editableExposures.FirstOrDefault(exposure => exposure.Service.Name == serviceName)?.Layer.ServiceLayerIndex);

    private async Task LoadLayerFieldsAndSettingsAsync(string serviceName, long generation)
    {
        try
        {
            await LoadAvailableFieldsAsync(Layer!.LayerId, generation);
            if (generation != _generation) return;
            await HydrateForServiceAsync(serviceName, generation);
        }
        finally
        {
            if (generation == _generation)
            {
                _loading = false;
                await ReportCountsAsync();
            }
        }
    }

    private async Task LoadAvailableFieldsAsync(int layerId, long generation)
    {
        if (Fields is { Count: > 0 })
        {
            _availableFields = Fields;
            return;
        }

        _availableFields = [];
        var fieldsOp = ServiceProvider.GetService<IConsoleLayerFieldsOperation>();
        if (fieldsOp is null) return;

        var fieldsResult = await fieldsOp.GetFieldsAsync(layerId);
        if (generation == _generation && fieldsResult.Bound && fieldsResult.Fields.Count > 0)
        {
            _availableFields = fieldsResult.Fields;
        }
    }

    private async Task HydrateForServiceAsync(string serviceName, long generation)
    {
        var snapshot = await LayerMetadata.GetSettingsAsync(AddressFor(serviceName));
        if (generation != _generation) return;

        _snapshot = snapshot;
        _form = LayerSettingsFormState.FromSnapshot(serviceName, snapshot);
        _baseline = _form.Clone();
        SyncGlobalIdCustomMode();
        await ReportCountsAsync();
    }

    private void SyncGlobalIdCustomMode()
    {
        if (!string.IsNullOrWhiteSpace(_form.GlobalIdField)
            && _availableFields.Count > 0
            && !_availableFields.Any(f => string.Equals(f.Name, _form.GlobalIdField, StringComparison.Ordinal)))
        {
            _globalIdCustomMode = true;
        }
    }

    private async Task OnServiceChangedAsync(ChangeEventArgs e)
    {
        var nextService = e.Value?.ToString() ?? string.Empty;
        if (string.Equals(_form.ServiceName, nextService, StringComparison.Ordinal)) return;

        var generation = ++_generation;
        _result = null;
        _globalIdCustomMode = false;
        _snapshot = ConsoleLayerSettingsSnapshot.Unavailable();
        _form = new LayerSettingsFormState { ServiceName = nextService };
        _baseline = _form.Clone();
        if (Layer is null)
        {
            await ReportCountsAsync();
            return;
        }

        _loading = true;
        await ReportCountsAsync();
        try
        {
            await HydrateForServiceAsync(nextService, generation);
        }
        finally
        {
            if (generation == _generation)
            {
                _loading = false;
                await ReportCountsAsync();
            }
        }
    }

    private Task OnMinScaleChangedAsync(ChangeEventArgs e)
    {
        _form.MinScale = ParseNullableDouble(e.Value);
        return ReportCountsAsync();
    }

    private Task OnMaxScaleChangedAsync(ChangeEventArgs e)
    {
        _form.MaxScale = ParseNullableDouble(e.Value);
        return ReportCountsAsync();
    }

    private Task OnDisplayFieldChangedAsync(ChangeEventArgs e)
    {
        var value = e.Value?.ToString();
        _form.DisplayField = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        return ReportCountsAsync();
    }

    private Task OnTimeAwareChangedAsync(ChangeEventArgs e)
    {
        var isChecked = ParseBool(e.Value);
        _form.TimeAware = isChecked;
        if (!isChecked)
        {
            _form.TimeField = null;
        }
        else if (string.IsNullOrWhiteSpace(_form.TimeField) && TimeFieldCandidates.Count > 0)
        {
            _form.TimeField = TimeFieldCandidates[0].Name;
        }

        return ReportCountsAsync();
    }

    private Task OnTimeFieldChangedAsync(ChangeEventArgs e)
    {
        var value = e.Value?.ToString();
        _form.TimeField = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        return ReportCountsAsync();
    }

    private Task OnGlobalIdSelectChangedAsync(ChangeEventArgs e)
    {
        var value = e.Value?.ToString() ?? string.Empty;
        if (string.Equals(value, CustomOptionValue, StringComparison.Ordinal))
        {
            _globalIdCustomMode = true;
        }
        else
        {
            _globalIdCustomMode = false;
            _form.GlobalIdField = string.IsNullOrWhiteSpace(value) ? null : value;
        }

        return ReportCountsAsync();
    }

    private Task OnGlobalIdInputChangedAsync(ChangeEventArgs e)
    {
        _form.GlobalIdField = e.Value?.ToString();
        return ReportCountsAsync();
    }

    private Task OnAllowCreateCheckboxChangedAsync(ChangeEventArgs e) { _form.AllowCreate = ParseBool(e.Value); return ReportCountsAsync(); }
    private Task OnAllowUpdateCheckboxChangedAsync(ChangeEventArgs e) { _form.AllowUpdate = ParseBool(e.Value); return ReportCountsAsync(); }
    private Task OnAllowDeleteCheckboxChangedAsync(ChangeEventArgs e) { _form.AllowDelete = ParseBool(e.Value); return ReportCountsAsync(); }
    private Task OnSupportsAttachmentsCheckboxChangedAsync(ChangeEventArgs e) { _form.SupportsAttachments = ParseBool(e.Value); return ReportCountsAsync(); }

    private Task ResetAsync()
    {
        _form = _baseline.Clone();
        _globalIdCustomMode = false;
        SyncGlobalIdCustomMode();
        _result = null;
        return ReportCountsAsync();
    }

    private async Task SaveAsync()
    {
        if (_saving || Layer is null) return;
        var generation = _generation;
        var context = new LayerSettingsChangeContext
        {
            Address = AddressFor(_form.ServiceName),
            Baseline = _baseline,
            HasFeatureServer = _editableExposures.Count > 0,
            EditingHydrated = _snapshot.EditingHydrated,
        };
        var change = _form.BuildChange(context);
        var submitted = _form.Clone();
        _result = null;

        await Notifications.RunGuardedAsync(
            () => PersistSettingsAsync(change, submitted, generation),
            setBusy: busy =>
            {
                if (generation == _generation)
                {
                    _saving = busy;
                    _ = ReportCountsAsync();
                    StateHasChanged();
                }
            },
            failureMessage: "Couldn't save layer settings");

        if (generation == _generation) await ReportCountsAsync();
    }

    private async Task PersistSettingsAsync(ConsoleLayerEditingChange change, LayerSettingsFormState submitted, long generation)
    {
        var result = await LayerMetadata.SetEditingAsync(change);
        if (generation != _generation) return;

        _result = result;
        if (result.Succeeded)
        {
            _baseline = submitted;
            _snapshot = _snapshot with
            {
                AllowCreate = submitted.AllowCreate,
                AllowUpdate = submitted.AllowUpdate,
                AllowDelete = submitted.AllowDelete
            };
        }

        await ReportCountsAsync();
    }

    private async Task ReportCountsAsync()
    {
        var unsaved = Layer is null ? 0 : ChangedFields;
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

    private static bool IsDateField(ConsoleLayerField field) =>
        !string.IsNullOrWhiteSpace(field.Type)
        && (field.Type.Contains("date", StringComparison.OrdinalIgnoreCase)
            || field.Type.Contains("time", StringComparison.OrdinalIgnoreCase));

    private static string FormatFieldOption(ConsoleLayerField field) =>
        !string.IsNullOrWhiteSpace(field.Alias) && !string.Equals(field.Alias, field.Name, StringComparison.Ordinal)
            ? $"{field.Alias} ({field.Name})"
            : field.Name;

    private static string FormatScale(double? value) =>
        value.HasValue ? value.Value.ToString(CultureInfo.InvariantCulture) : string.Empty;

    private static double? ParseNullableDouble(object? value) =>
        double.TryParse(value?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : null;

    private static bool ParseBool(object? value) =>
        value is bool b ? b : string.Equals(value?.ToString(), "true", StringComparison.OrdinalIgnoreCase);
}
