using Honua.Console.Shell.Components;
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

    private IConsoleLayerFieldsOperation? LayerFields => ServiceProvider.GetService<IConsoleLayerFieldsOperation>();
    private IConsoleLayerFilterOperation? LayerFilter => ServiceProvider.GetService<IConsoleLayerFilterOperation>();
    private IConsoleNotificationService? Notifications => ServiceProvider.GetService<IConsoleNotificationService>();

    private int? _loadedLayerId;
    private long _generation;
    private bool _loading;

    private ConsoleLayerFields _fields = ConsoleLayerFields.Unbound("Loading…");
    private readonly Dictionary<string, FieldEdit> _fieldEdits = new(StringComparer.Ordinal);
    private bool _rereadFailed;
    private bool _savingFields;
    private bool _syncingSchema;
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
        _savingFields = _syncingSchema = false;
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

        _fieldResult = null;
        return EmitCountsAsync();
    }

    private Task SaveAllFieldsAsync()
    {
        if (LayerFields is not { } fieldsOp || _savingFields) return Task.CompletedTask;
        var (submittedByName, changes) = CollectDirtyFieldChanges();
        if (changes.Count == 0) return Task.CompletedTask;

        var generation = _generation;
        var layerId = LayerId;
        _fieldResult = null;
        return RunGuardedAsync(
            async () =>
            {
                var result = await fieldsOp.SetFieldsConfigurationAsync(layerId, changes);
                if (generation != _generation) return;
                _fieldResult = result;
                if (result.Succeeded) await RefreshFieldsAfterSaveAsync(generation, submittedByName);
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

    private async Task RefreshFieldsAfterSaveAsync(
        long generation,
        IReadOnlyDictionary<string, FieldEdit>? submittedByName = null)
    {
        if (LayerFields is not { } fieldsOp) return;
        var refreshed = await fieldsOp.GetFieldsAsync(LayerId);
        if (generation != _generation) return;
        _rereadFailed = !refreshed.Bound;
        ApplyLoadedFields(refreshed.Bound ? refreshed : WithSubmittedEdits(submittedByName), submittedByName);
        if (refreshed.Bound) await FieldsLoaded.InvokeAsync(refreshed.Fields);
        await EmitCountsAsync();
    }

    private ConsoleLayerFields WithSubmittedEdits(IReadOnlyDictionary<string, FieldEdit>? submittedByName) => _fields with
    {
        Fields = _fields.Fields
            .Select(field => submittedByName?.GetValueOrDefault(field.Name) is { } submitted
                ? field with { Alias = submitted.Alias, Hidden = submitted.Hidden }
                : field)
            .ToArray(),
    };

    private Task SyncSchemaAsync()
    {
        if (LayerFields is not { } fieldsOp || _syncingSchema) return Task.CompletedTask;
        var generation = _generation;
        var layerId = LayerId;
        _syncResult = null;
        return RunGuardedAsync(
            async () =>
            {
                var result = await fieldsOp.SyncSchemaAsync(layerId);
                if (generation != _generation) return;
                _syncResult = result;
                if (result.Succeeded) await RefreshFieldsAfterSaveAsync(generation);
            },
            BusySetter(generation, busy => _syncingSchema = busy),
            "Couldn't sync table schema");
    }

    private void ApplyLoadedFields(
        ConsoleLayerFields fields,
        IReadOnlyDictionary<string, FieldEdit>? submittedByName = null)
    {
        var nextEdits = new Dictionary<string, FieldEdit>(StringComparer.Ordinal);
        foreach (var layerField in fields.Fields)
        {
            nextEdits[layerField.Name] = MergeFieldEdit(layerField, submittedByName);
        }

        _fields = fields;
        _fieldEdits.Clear();
        foreach (var (name, edit) in nextEdits) _fieldEdits[name] = edit;
    }

    private FieldEdit MergeFieldEdit(ConsoleLayerField layerField, IReadOnlyDictionary<string, FieldEdit>? submittedByName)
    {
        var previous = _fields.Fields.FirstOrDefault(f => string.Equals(f.Name, layerField.Name, StringComparison.Ordinal));
        FieldEdit? baseline = submittedByName is not null && submittedByName.TryGetValue(layerField.Name, out var submitted)
            ? submitted
            : previous is not null ? new FieldEdit { Alias = previous.Alias, Hidden = previous.Hidden } : null;

        if (_fieldEdits.TryGetValue(layerField.Name, out var existing) && baseline is not null)
        {
            return new FieldEdit
            {
                Alias = NormalizeAlias(existing.Alias) == NormalizeAlias(baseline.Alias) ? layerField.Alias : existing.Alias,
                Hidden = existing.Hidden == baseline.Hidden ? layerField.Hidden : existing.Hidden,
            };
        }

        return new FieldEdit { Alias = layerField.Alias, Hidden = layerField.Hidden };
    }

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
        var layerId = LayerId;
        _domainModalResult = _domainResult = null;
        return RunGuardedAsync(
            async () =>
            {
                var result = await fieldsOp.SetDomainAsync(layerId, authoring);
                if (generation != _generation) return;
                if (result.Succeeded)
                {
                    _domainResult = result;
                    _editingDomainField = null;
                    _domainModalResult = null;
                    _domainModalUnsavedCount = 0;
                    await RefreshFieldsAfterSaveAsync(generation);
                }
                else
                {
                    _domainModalResult = _domainResult = result;
                }
            },
            BusySetter(generation, busy => _savingDomain = busy),
            "Couldn't save domain");
    }

    private Action<bool> BusySetter(long generation, Action<bool> assign) => busy =>
    {
        if (generation != _generation) return;
        assign(busy);
        EmitCountsSynchronously();
        StateHasChanged();
    };
}
