using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

namespace Honua.Console.Shell.Components.Operate;

public sealed partial class LayerSettingsPanel : IAsyncDisposable
{
    private const string CustomOptionValue = "__custom__";

    [Inject] private IJSRuntime JS { get; set; } = default!;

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
    private SaveRefusal? _refusal;
    private int _resetCount;
    private bool _disposed;

    // The last save without a confirmation, until the stored settings have been read again.
    private UnconfirmedLayerSettings? _unconfirmed;
    private NumberFormCheck? _numberCheck;
    private ElementReference _fieldsElement;
    private int _lastReportedUnsaved = -1;
    private int _lastReportedPending = -1;

    private NumberFormCheck NumberCheck => _numberCheck ??= new(JS, OnNumberCheckChanged);

    private bool HasDateFields => _availableFields.Any(IsDateField);

    private IReadOnlyList<ConsoleLayerField> TimeFieldCandidates =>
        HasDateFields ? _availableFields.Where(IsDateField).ToArray() : _availableFields;

    private string ScalePlaceholder => _snapshot.DisplayHydrated ? "0 (no limit)" : "(unchanged)";

    private string DisplayFieldPlaceholder => _snapshot.DisplayHydrated ? "(default)" : "(unchanged)";

    private string GlobalIdPlaceholder => _snapshot.EditingHydrated ? "(none)" : "(unchanged)";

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

    private bool LacksNewTimeField => _form.LacksTimeField && !_baseline.TimeAware;

    private int ChangedFields => BuildChange().ChangedSettingCount + NumberCheck.InvalidTextCount + (LacksNewTimeField ? 1 : 0);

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
        _unconfirmed = null;
        ClearOutcome();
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
        if (_saving || string.Equals(_form.ServiceName, nextService, StringComparison.Ordinal)) return;

        var generation = ++_generation;
        _unconfirmed = null;
        ClearOutcome();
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
        else if (string.IsNullOrWhiteSpace(_form.TimeField))
        {
            _form.TimeField = _baseline.TimeField ?? TimeFieldCandidates.FirstOrDefault()?.Name;
        }

        return ReportCountsAsync();
    }

    private Task OnTimeFieldChangedAsync(ChangeEventArgs e)
    {
        var value = e.Value?.ToString();
        _form.TimeField = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        return ReportCountsAsync();
    }

    private Task OnEndTimeFieldChangedAsync(string? value)
    {
        _form.EndTimeField = value;
        return ReportCountsAsync();
    }

    private Task OnTrackFieldChangedAsync(string? value)
    {
        _form.TrackIdField = value;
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
        if (_saving) return Task.CompletedTask;
        _form = _baseline.Clone();
        _globalIdCustomMode = false;
        SyncGlobalIdCustomMode();
        _resetCount++;
        ClearOutcome();
        return ReportCountsAsync();
    }

    private void ClearOutcome()
    {
        if (_unconfirmed is null) _result = null;
        _refusal = null;
        NumberCheck.Reset();
    }

    private void OnNumberCheckChanged()
    {
        _ = ReportCountsAsync();
        StateHasChanged();
    }

    private async Task SaveAsync()
    {
        if (_saving || NumberCheck.Running || Layer is null) return;
        var generation = _generation;
        ClearOutcome();
        if (!await NumberCheck.PassesAsync(_fieldsElement) || generation != _generation) return;
        var submission = new Submission(_form, _form.Clone());
        if (_form.LacksTimeField)
        {
            _refusal = new("Nothing was saved. Choose a time field, or turn off Time-aware layer.", () => _form.LacksTimeField);
            return;
        }

        await Notifications.RunGuardedAsync(
            () => SendChangeAsync(submission, generation),
            setBusy: busy => { if (generation == _generation) ShowSaving(busy); },
            failureMessage: "Couldn't save layer settings");

        if (generation == _generation) await ReportCountsAsync();
    }

    // Edits go into Form, also while a read runs. A read afterwards puts a new form in its place.
    private sealed record Submission(LayerSettingsFormState Form, LayerSettingsFormState Entries)
    {
        public bool IsEdited => !Form.HasSameEntriesAs(Entries);
    }

    private async Task SendChangeAsync(Submission submission, long generation)
    {
        if (_unconfirmed is { } unconfirmed && !await ReadStoredSettingsAgainAsync(unconfirmed, generation))
        {
            _refusal = new(SaveRefusal.NotReadAgain, () => _unconfirmed is not null);
            return;
        }

        if (generation != _generation) return;
        var change = BuildChange();
        if (change.ChangedSettingCount == 0)
        {
            _refusal = new(SaveRefusal.NoChanges, () => BuildChange().ChangedSettingCount == 0);
            return;
        }

        if (submission.IsEdited)
        {
            _refusal = SaveRefusal.EditedMeanwhile(() => ChangedFields);
            return;
        }

        await PersistSettingsAsync(new(change, _form.Clone()), generation);
    }

    private ConsoleLayerEditingChange BuildChange() => _form.BuildChange(new()
    {
        Address = AddressFor(_form.ServiceName),
        Baseline = _baseline,
        HasFeatureServer = _editableExposures.Count > 0,
    });

    private Action<bool> ShowSaving => busy =>
    {
        _saving = busy;
        _ = ReportCountsAsync();
        StateHasChanged();
    };

    private async Task PersistSettingsAsync(UnconfirmedLayerSettings save, long generation)
    {
        _unconfirmed = save;
        var result = await LayerMetadata.SetEditingAsync(save.Change);
        if (generation != _generation) return;

        _result = result;
        if (result.Succeeded)
        {
            _unconfirmed = null;
            _baseline = save.Submitted;
            _snapshot = _snapshot with
            {
                AllowCreate = save.Submitted.AllowCreate,
                AllowUpdate = save.Submitted.AllowUpdate,
                AllowDelete = save.Submitted.AllowDelete
            };
        }
        else
        {
            await ReadStoredSettingsAgainAsync(save, generation);
        }
    }

    // False while a value that was read before cannot be read again, because a save would compare with an outdated value.
    private async Task<bool> ReadStoredSettingsAgainAsync(UnconfirmedLayerSettings save, long generation)
    {
        var stored = await LayerMetadata.GetSettingsAsync(AddressFor(save.Submitted.ServiceName));
        if (generation != _generation) return false;
        if ((_snapshot.EditingHydrated && !stored.EditingHydrated) || (_snapshot.DisplayHydrated && !stored.DisplayHydrated)) return false;

        var baseline = LayerSettingsFormState.FromSnapshot(save.Submitted.ServiceName, stored);
        _form = _form.KeepEdits(_baseline, save.Submitted, baseline);
        _baseline = baseline;
        _snapshot = stored;
        SyncGlobalIdCustomMode();
        if (!save.IsSettledBy(stored)) return true;

        _unconfirmed = null;
        if (_result?.State == ConsoleWriteOutcome.UnverifiedState) _result = _result with { Detail = SaveRefusal.ReadAgainDetail };
        return true;
    }

    public ValueTask DisposeAsync()
    {
        _generation++;
        _disposed = true;
        return _numberCheck?.DisposeAsync() ?? ValueTask.CompletedTask;
    }

    private async Task ReportCountsAsync()
    {
        if (_disposed) return;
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

    internal static string FormatFieldOption(ConsoleLayerField field) =>
        !string.IsNullOrWhiteSpace(field.Alias) && !string.Equals(field.Alias, field.Name, StringComparison.Ordinal)
            ? $"{field.Alias} ({field.Name})"
            : field.Name;

    private static bool ParseBool(object? value) =>
        value is bool b ? b : string.Equals(value?.ToString(), "true", StringComparison.OrdinalIgnoreCase);
}
