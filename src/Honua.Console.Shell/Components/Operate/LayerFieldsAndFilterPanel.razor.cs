using Honua.Console.Shell.Components;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Components.Operate;

public partial class LayerFieldsAndFilterPanel : IDisposable
{
    [Inject] private IServiceProvider ServiceProvider { get; set; } = default!;

    [Parameter, EditorRequired] public int LayerId { get; set; }
    [Parameter] public string? LayerName { get; set; }
    [Parameter] public bool ShowFilter { get; set; } = true;
    [Parameter] public bool ShowFields { get; set; } = true;
    [Parameter] public EventCallback<int> UnsavedCountChanged { get; set; }
    [Parameter] public EventCallback<int> PendingCountChanged { get; set; }
    [Parameter] public EventCallback<IReadOnlyList<ConsoleLayerField>> FieldsLoaded { get; set; }
    [Parameter] public EventCallback OnFilterSaved { get; set; }

    private IConsoleLayerFieldsOperation? LayerFields => ServiceProvider.GetService<IConsoleLayerFieldsOperation>();
    private IConsoleLayerFilterOperation? LayerFilter => ServiceProvider.GetService<IConsoleLayerFilterOperation>();
    private IConsoleNotificationService? Notifications => ServiceProvider.GetService<IConsoleNotificationService>();

    private int? _loadedLayerId;
    private long _generation;
    private bool _loading;

    private ConsoleLayerFields _fields = ConsoleLayerFields.Unbound("Loading…");
    private readonly Dictionary<string, FieldEdit> _fieldEdits = new(StringComparer.Ordinal);
    private bool _rereadFailed;

    // What was sent in a save that was not confirmed, until the fields have been read again.
    private Dictionary<string, FieldEdit>? _unconfirmedEdits;
    private bool _savingFields;
    private bool _syncingSchema;
    private bool _readingFields;
    private ConsoleSetDomainResult? _fieldResult;
    private ConsoleSyncSchemaResult? _syncResult;

    private ConsoleLayerField? _editingDomainField;
    private bool _savingDomain;
    private ConsoleSetDomainResult? _domainResult;
    private ConsoleSetDomainResult? _domainModalResult;
    private int _domainModalUnsavedCount;

    private int _lastReportedUnsaved = -1;
    private int _lastReportedPending = -1;

    public void Dispose() => ++_generation;

    private sealed class FieldEdit
    {
        public string? Alias { get; set; }
        public bool Hidden { get; set; }
    }

    private int DirtyFieldRowCount => ShowFields && _fields.Bound
        ? _fields.Fields.Count(layerField => IsFieldDirty(layerField, EditFor(layerField.Name)))
        : 0;

    private int DirtyFieldChangeCount => ShowFields && _fields.Bound
        ? _fields.Fields.Sum(layerField => FieldChangeCount(layerField, EditFor(layerField.Name)))
        : 0;

    private int TotalUnsavedCount => FilterChangedCount + DirtyFieldChangeCount + _domainModalUnsavedCount;

    private int TotalPendingCount =>
        (_loading ? 1 : 0)
        + (_savingFilter ? 1 : 0)
        + (_savingFields ? 1 : 0)
        + (_syncingSchema ? 1 : 0)
        + (_readingFields ? 1 : 0)
        + (_savingDomain ? 1 : 0);

    protected override async Task OnParametersSetAsync()
    {
        if (_loadedLayerId == LayerId) return;
        _loadedLayerId = LayerId;
        var generation = ++_generation;
        ResetState();
        _loading = true;
        await EmitCountsAsync();
        try
        {
            await LoadLayerDataAsync(generation);
        }
        finally
        {
            if (generation == _generation)
            {
                _loading = false;
                await EmitCountsAsync();
            }
        }
    }

    private async Task LoadLayerDataAsync(long generation)
    {
        Task<ConsoleLayerFilter>? filterTask = ShowFilter && LayerFilter is { } filterOp
            ? filterOp.GetFilterAsync(LayerId)
            : null;
        Task<ConsoleLayerFields>? fieldsTask = LayerFields is { } fieldsOp
            ? fieldsOp.GetFieldsAsync(LayerId)
            : null;

        await AwaitBothAsync(filterTask, fieldsTask);
        if (generation != _generation) return;

        if (filterTask is not null) ApplyLoadedFilter(await filterTask);
        if (fieldsTask is not null)
        {
            var fields = await fieldsTask;
            ApplyLoadedFields(fields);
            if (fields.Bound) await FieldsLoaded.InvokeAsync(fields.Fields);
        }
        else
        {
            _fields = ConsoleLayerFields.Unbound("Field metadata is not configured for this host.");
        }
    }

    private static async Task AwaitBothAsync(Task? first, Task? second)
    {
        if (first is not null && second is not null) await Task.WhenAll(first, second);
        else if (first is not null) await first;
        else if (second is not null) await second;
    }

    private void ResetState()
    {
        ResetFilterState();
        _fields = ConsoleLayerFields.Unbound("Loading…");
        _fieldEdits.Clear();
        _rereadFailed = false;
        _unconfirmedEdits = null;
        _savingFields = _syncingSchema = _readingFields = false;
        _fieldResult = null;
        _syncResult = null;
        _editingDomainField = null;
        _savingDomain = false;
        _domainResult = _domainModalResult = null;
        _domainModalUnsavedCount = 0;
    }

    private FieldEdit EditFor(string fieldName) =>
        _fieldEdits.TryGetValue(fieldName, out var edit) ? edit : new FieldEdit();

    private Task UpdateAliasAsync(string fieldName, string? alias)
    {
        if (_fieldEdits.TryGetValue(fieldName, out var edit)) edit.Alias = alias;
        else _fieldEdits[fieldName] = new FieldEdit { Alias = alias };
        return EmitCountsAsync();
    }

    private Task UpdateVisibleAsync(string fieldName, ChangeEventArgs args)
    {
        var hidden = args.Value is not bool visible || !visible;
        if (_fieldEdits.TryGetValue(fieldName, out var edit)) edit.Hidden = hidden;
        else _fieldEdits[fieldName] = new FieldEdit { Hidden = hidden };
        return EmitCountsAsync();
    }

    private Task ResetFieldEditsAsync()
    {
        foreach (var layerField in _fields.Fields)
        {
            _fieldEdits[layerField.Name] = new FieldEdit { Alias = layerField.Alias, Hidden = layerField.Hidden };
        }

        if (_unconfirmedEdits is null) _fieldResult = null;
        return EmitCountsAsync();
    }

    private Task SaveAllFieldsAsync()
    {
        if (LayerFields is not { } fieldsOp || !CanSaveFields) return Task.CompletedTask;
        var (submittedByName, changes) = CollectDirtyFieldChanges();
        var generation = _generation;
        var layerId = LayerId;
        _fieldResult = null;
        return RunGuardedAsync(
            async () =>
            {
                var result = await fieldsOp.SetFieldsConfigurationAsync(layerId, changes);
                if (generation != _generation) return;
                _fieldResult = result;
                if (result.Succeeded) _fields = WithSubmittedEdits(submittedByName);
                else _unconfirmedEdits = submittedByName;
                await ReadFieldsAgainAsync(generation);
            },
            BusySetter(generation, busy => _savingFields = busy),
            "Couldn't save field changes");
    }

    private (Dictionary<string, FieldEdit> Submitted, List<ConsoleFieldConfigurationChange> Changes) CollectDirtyFieldChanges()
    {
        var submittedByName = new Dictionary<string, FieldEdit>(StringComparer.Ordinal);
        var changes = new List<ConsoleFieldConfigurationChange>();
        foreach (var layerField in _fields.Fields)
        {
            var edit = EditFor(layerField.Name);
            if (!IsFieldDirty(layerField, edit)) continue;
            submittedByName[layerField.Name] = new FieldEdit { Alias = edit.Alias, Hidden = edit.Hidden };
            changes.Add(new ConsoleFieldConfigurationChange
            {
                FieldName = layerField.Name,
                AliasChanged = NormalizeAlias(edit.Alias) != NormalizeAlias(layerField.Alias),
                Alias = edit.Alias,
                Hidden = edit.Hidden == layerField.Hidden ? null : edit.Hidden,
            });
        }

        return (submittedByName, changes);
    }

    private bool IsFieldsBusy => _savingFields || _syncingSchema || _savingDomain || _readingFields;

    private bool CanSaveFields => !IsFieldsBusy && _unconfirmedEdits is null && DirtyFieldRowCount > 0;

    // A domain save replaces the whole stored domain, so it needs the fields as they are after the last save.
    private bool CanEditDomain => !_rereadFailed && !IsFieldsBusy;

    private Task ReadFieldsAgainAsync()
    {
        if (IsFieldsBusy) return Task.CompletedTask;
        var generation = _generation;
        return RunGuardedAsync(
            () => ReadFieldsAgainAsync(generation),
            BusySetter(generation, busy => _readingFields = busy),
            "Couldn't read the fields");
    }

    private async Task ReadFieldsAgainAsync(long generation)
    {
        if (LayerFields is not { } fieldsOp) return;
        _rereadFailed = true;
        var stored = await fieldsOp.GetFieldsAsync(LayerId);
        if (generation != _generation || !stored.Bound) return;
        _rereadFailed = false;
        ApplyLoadedFields(stored);
        _unconfirmedEdits = null;
        _fieldResult = DescribeReadAgain(_fieldResult);
        _domainResult = DescribeReadAgain(_domainResult);
        _domainModalResult = DescribeReadAgain(_domainModalResult);
        if (_editingDomainField is { } edited) _editingDomainField = stored.Fields.FirstOrDefault(field => field.Name == edited.Name) ?? edited;
        await FieldsLoaded.InvokeAsync(stored.Fields);
        await EmitCountsAsync();
    }

    private static ConsoleSetDomainResult? DescribeReadAgain(ConsoleSetDomainResult? result) =>
        result?.State == ConsoleWriteOutcome.UnverifiedState
            ? result with { Detail = "The save was not confirmed. The fields have been read again since. This page keeps your entries, which may differ from them." }
            : result;

    private ConsoleLayerFields WithSubmittedEdits(Dictionary<string, FieldEdit> submittedByName) => _fields with
    {
        Fields = _fields.Fields
            .Select(field => submittedByName.GetValueOrDefault(field.Name) is { } submitted
                ? field with { Alias = submitted.Alias, Hidden = submitted.Hidden }
                : field)
            .ToArray(),
    };

    private Task SyncSchemaAsync()
    {
        if (LayerFields is not { } fieldsOp || IsFieldsBusy) return Task.CompletedTask;
        var generation = _generation;
        var layerId = LayerId;
        _syncResult = null;
        return RunGuardedAsync(
            async () =>
            {
                var result = await fieldsOp.SyncSchemaAsync(layerId);
                if (generation != _generation) return;
                _syncResult = result;
                await ReadFieldsAgainAsync(generation);
            },
            BusySetter(generation, busy => _syncingSchema = busy),
            "Couldn't sync table schema");
    }

    private void ApplyLoadedFields(ConsoleLayerFields fields)
    {
        var nextEdits = new Dictionary<string, FieldEdit>(StringComparer.Ordinal);
        foreach (var layerField in fields.Fields) nextEdits[layerField.Name] = KeepEdit(layerField);
        _fields = fields;
        _fieldEdits.Clear();
        foreach (var (name, edit) in nextEdits) _fieldEdits[name] = edit;
    }

    // Follows the newly read field, except where the operator or an unconfirmed save departed from the last read.
    private FieldEdit KeepEdit(ConsoleLayerField stored)
    {
        var lastRead = _fields.Fields.FirstOrDefault(field => field.Name == stored.Name);
        if (lastRead is null || !_fieldEdits.TryGetValue(stored.Name, out var edit)) return new() { Alias = stored.Alias, Hidden = stored.Hidden };
        var submitted = _unconfirmedEdits?.GetValueOrDefault(stored.Name) ?? edit;
        return new()
        {
            Alias = IsSameAlias(edit.Alias, lastRead.Alias) && IsSameAlias(submitted.Alias, lastRead.Alias) ? stored.Alias : edit.Alias,
            Hidden = edit.Hidden == lastRead.Hidden && submitted.Hidden == lastRead.Hidden ? stored.Hidden : edit.Hidden,
        };
    }

    private static bool IsSameAlias(string? first, string? second) => NormalizeAlias(first) == NormalizeAlias(second);

    private void OpenDomainModal(ConsoleLayerField layerField)
    {
        _editingDomainField = layerField;
        _domainModalResult = _domainResult = null;
    }

    private Task CloseDomainModalAsync()
    {
        if (_savingDomain) return Task.CompletedTask;
        _editingDomainField = null;
        _domainModalResult = null;
        _domainModalUnsavedCount = 0;
        return EmitCountsAsync();
    }

    private Task OnDomainModalUnsavedChangedAsync(int count)
    {
        _domainModalUnsavedCount = count;
        return EmitCountsAsync();
    }

    private Task SaveDomainAsync(ConsoleDomainAuthoring authoring)
    {
        if (LayerFields is not { } fieldsOp || _savingDomain) return Task.CompletedTask;
        var generation = _generation;
        _domainModalResult = null;
        if (!_rereadFailed) _domainResult = null;
        return RunGuardedAsync(
            () => _rereadFailed ? ReadBeforeDomainSaveAsync(generation) : SendDomainAsync(fieldsOp, authoring, generation),
            BusySetter(generation, busy => _savingDomain = busy),
            "Couldn't save domain");
    }

    private async Task ReadBeforeDomainSaveAsync(long generation)
    {
        await ReadFieldsAgainAsync(generation);
        if (generation != _generation) return;
        _domainModalResult = new()
        {
            State = "Not saved",
            Detail = _rereadFailed
                ? "Nothing was saved. The fields could not be read again after the last save. Try again."
                : "Nothing was saved. The fields have now been read again. Check the entries, then save.",
        };
    }

    private async Task SendDomainAsync(IConsoleLayerFieldsOperation fieldsOp, ConsoleDomainAuthoring authoring, long generation)
    {
        var result = await fieldsOp.SetDomainAsync(LayerId, authoring);
        if (generation != _generation) return;
        _domainResult = result;
        if (result.Succeeded)
        {
            _editingDomainField = null;
            _domainModalUnsavedCount = 0;
        }
        else
        {
            _domainModalResult = result;
        }

        await ReadFieldsAgainAsync(generation);
    }

    private Action<bool> BusySetter(long generation, Action<bool> assign) => busy =>
    {
        if (generation != _generation) return;
        assign(busy);
        EmitCountsSynchronously();
        StateHasChanged();
    };
}
