using System.Globalization;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

namespace Honua.Console.Shell.Components.Operate;

public sealed partial class LayerRelationshipsPanel : IAsyncDisposable
{
    private const string CustomOptionValue = "__custom__";

    [Inject] private IJSRuntime JS { get; set; } = default!;

    [Parameter, EditorRequired]
    public OperateServiceLayer Layer { get; set; } = default!;

    [Parameter]
    public IReadOnlyList<OperateServiceLayer>? CatalogLayers { get; set; }

    [Parameter]
    public IReadOnlyList<OperateServiceDetail>? Services { get; set; }

    [Parameter]
    public IReadOnlyList<ConsoleLayerField>? Fields { get; set; }

    [Parameter]
    public EventCallback<int> UnsavedCountChanged { get; set; }

    [Parameter]
    public EventCallback<int> PendingCountChanged { get; set; }

    private string? _loadedLayerKey;
    private long _generation;
    private bool _loading;
    private bool _loadingForeignKeys;
    private bool _saving;
    private bool _disposed;
    private ConsoleLayerRelationships _relationships = ConsoleLayerRelationships.Unbound("Loading…");
    private ConsoleLayerForeignKeys _foreignKeys = ConsoleLayerForeignKeys.Unsupported();
    private IReadOnlyList<ConsoleLayerField> _availableFields = [];
    private readonly Dictionary<int, IReadOnlyList<ConsoleLayerField>> _relatedLayerFields = new();
    private HashSet<int>? _otherServiceRelationshipIds = new();
    private readonly List<LayerRelationshipDraftRow> _rows = new();

    // The lists this page knows: the one it last read, and one it sent since. Changes are counted against the first.
    private IReadOnlyList<ConsoleLayerRelationship[]> _knownLists = [[]];
    private bool _isSentListUnread;
    private bool _isStoredListUnreadable;
    private RelationshipListChange? _listChange;
    private ConsoleSetRelationshipsResult? _result;
    private SaveRefusal? _refusal;
    private NumberFormCheck? _numberCheck;
    private ElementReference _formElement;
    private int _lastReportedUnsaved = -1;
    private int _lastReportedPending = -1;

    private NumberFormCheck NumberCheck => _numberCheck ??= new(JS, OnNumberCheckChanged);

    private string EmptyListText => (_isSentListUnread, _knownLists[0].Length) switch
    {
        (true, _) => "This list is empty. The stored list has not been read since the last save.",
        (_, 0) => "No relationships are authored on this layer yet.",
        _ => $"This list is empty and not saved. The layer had {_knownLists[0].Length} relationship(s) when it was last read.",
    };

    private IReadOnlyList<CatalogLayerChoice> CatalogLayerChoices => BuildCatalogChoices();

    private int ChangedFields => ChangedValues + NumberCheck.InvalidTextCount;

    private int ChangedValues => LayerRelationshipDraftRow.CountChanges(_rows, _knownLists[0]);

    protected override async Task OnParametersSetAsync()
    {
        if (Fields is { Count: > 0 })
        {
            _availableFields = Fields;
            if (Layer is not null) _relatedLayerFields[Layer.LayerId] = Fields;
        }

        var layerKey = Layer?.CanonicalResourceId;
        if (string.Equals(_loadedLayerKey, layerKey, StringComparison.Ordinal)) return;

        await InitializeLayerAsync(layerKey);
    }

    private async Task InitializeLayerAsync(string? layerKey)
    {
        _loadedLayerKey = layerKey;
        var generation = ++_generation;
        ResetState();

        if (Layer is null)
        {
            _availableFields = [];
            _loading = false;
            _loadingForeignKeys = false;
            await ReportCountsAsync();
            return;
        }

        _loading = true;
        await ReportCountsAsync();
        await LoadLayerRelationshipsAsync(Layer.LayerId, generation);
    }

    private void ResetState()
    {
        _rows.Clear();
        _knownLists = [[]];
        _isSentListUnread = _isStoredListUnreadable = false;
        _listChange = null;
        ClearOutcome();
        _saving = false;
        _relationships = ConsoleLayerRelationships.Unbound("Loading…");
        _foreignKeys = ConsoleLayerForeignKeys.Unsupported();
        _relatedLayerFields.Clear();
        _otherServiceRelationshipIds = new();
    }

    private async Task LoadLayerRelationshipsAsync(int layerId, long generation)
    {
        try
        {
            var relationships = await LayerRelationships.GetRelationshipsAsync(layerId);
            if (generation != _generation) return;
            _relationships = relationships;
            if (!relationships.Bound) return;

            _rows.AddRange(LayerRelationshipDraftRow.FromList(relationships.Relationships));
            _knownLists = [CurrentRelationships()];

            await LoadServiceRelationshipIdsAsync(layerId, generation);
            if (generation != _generation) return;

            await LoadLayerFieldsAsync(layerId, generation);
            if (generation != _generation) return;

            await LoadForeignKeysAndRelatedFieldsAsync(layerId, generation);
        }
        finally
        {
            if (generation == _generation)
            {
                _loading = false;
                _loadingForeignKeys = false;
                await ReportCountsAsync();
            }
        }
    }

    private async Task LoadLayerFieldsAsync(int layerId, long generation)
    {
        if (Fields is { Count: > 0 })
        {
            _availableFields = Fields;
            _relatedLayerFields[layerId] = Fields;
            return;
        }

        _availableFields = [];
        var fieldsOp = ServiceProvider.GetService<IConsoleLayerFieldsOperation>();
        if (fieldsOp is null) return;

        var fieldsResult = await fieldsOp.GetFieldsAsync(layerId);
        if (generation == _generation && fieldsResult.Bound && fieldsResult.Fields.Count > 0)
        {
            _availableFields = fieldsResult.Fields;
            _relatedLayerFields[layerId] = fieldsResult.Fields;
        }
    }

    private async Task LoadForeignKeysAndRelatedFieldsAsync(int layerId, long generation)
    {
        _loadingForeignKeys = true;
        var fkResult = await LayerRelationships.GetForeignKeysAsync(layerId);
        if (generation != _generation) return;
        _foreignKeys = fkResult;
        _loadingForeignKeys = false;

        await LoadRelatedLayerFieldsAsync(generation);
    }

    private async Task LoadRelatedLayerFieldsAsync(long generation)
    {
        foreach (var relatedId in _rows.Where(r => r.RelatedLayerId.HasValue).Select(r => r.RelatedLayerId!.Value).Distinct().ToArray())
        {
            await EnsureDestinationFieldsLoadedAsync(relatedId, generation);
            if (generation != _generation) return;
        }
    }

    private IReadOnlyList<CatalogLayerChoice> BuildCatalogChoices()
    {
        var map = new Dictionary<int, string>();
        if (CatalogLayers is not null)
        {
            foreach (var layer in CatalogLayers) map.TryAdd(layer.LayerId, layer.Name);
        }

        if (Layer is not null) map.TryAdd(Layer.LayerId, Layer.Name);

        foreach (var fk in _foreignKeys.ForeignKeys)
        {
            if (fk.EffectiveRelatedLayerId is not { } id) continue;
            var label = !string.IsNullOrWhiteSpace(fk.RelatedLayerName)
                ? fk.RelatedLayerName
                : !string.IsNullOrWhiteSpace(fk.RelatedTableName)
                    ? fk.RelatedTableName
                    : $"Layer {id}";
            map.TryAdd(id, label);
        }

        return map
            .Select(kv => new CatalogLayerChoice(kv.Key, kv.Value))
            .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(c => c.LayerId)
            .ToArray();
    }

    private IReadOnlyList<ConsoleLayerField> GetDestinationFields(int? relatedLayerId) =>
        relatedLayerId.HasValue && _relatedLayerFields.TryGetValue(relatedLayerId.Value, out var fields)
            ? fields
            : [];

    private async Task EnsureDestinationFieldsLoadedAsync(int relatedLayerId, long generation)
    {
        if (_relatedLayerFields.ContainsKey(relatedLayerId)) return;
        var fieldsOp = ServiceProvider.GetService<IConsoleLayerFieldsOperation>();
        if (fieldsOp is null) return;

        var fieldsResult = await fieldsOp.GetFieldsAsync(relatedLayerId);
        if (generation == _generation && fieldsResult.Bound && fieldsResult.Fields.Count > 0)
        {
            _relatedLayerFields[relatedLayerId] = fieldsResult.Fields;
        }
    }

    private Task AddRowAsync()
    {
        _rows.Add(LayerRelationshipDraftRow.CreateNew(NextEsriRelationshipId()));
        return ReportCountsAsync();
    }

    private async Task AddFromForeignKeyAsync(ConsoleLayerForeignKeySuggestion fk)
    {
        var row = LayerRelationshipDraftRow.FromForeignKey(fk, NextEsriRelationshipId());
        _rows.Add(row);

        if (row.RelatedLayerId is { } relatedLayerId)
        {
            await EnsureDestinationFieldsLoadedAsync(relatedLayerId, _generation);
        }

        await ReportCountsAsync();
    }

    private Task RemoveRowAsync(LayerRelationshipDraftRow row)
    {
        _rows.Remove(row);
        return ReportCountsAsync();
    }

    private async Task OnRelatedLayerSelectChangedAsync(LayerRelationshipDraftRow row, ChangeEventArgs e)
    {
        var raw = e.Value?.ToString() ?? string.Empty;
        if (string.Equals(raw, CustomOptionValue, StringComparison.Ordinal))
        {
            row.CustomRelatedLayerMode = true;
        }
        else if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedId))
        {
            row.CustomRelatedLayerMode = false;
            row.RelatedLayerId = parsedId;
            await EnsureDestinationFieldsLoadedAsync(parsedId, _generation);
        }
        else
        {
            row.CustomRelatedLayerMode = false;
            row.RelatedLayerId = null;
        }

        await ReportCountsAsync();
    }

    private static string RelatedInputName(LayerRelationshipDraftRow row) => $"related-layer-{row.Key}";

    private Task OnRelationshipIdChangedAsync(LayerRelationshipDraftRow row, double? id)
    {
        row.EsriRelationshipId = (int?)id;
        return ReportCountsAsync();
    }

    private async Task OnRelatedLayerIdChangedAsync(LayerRelationshipDraftRow row, double? id)
    {
        row.RelatedLayerId = (int?)id;
        if (row.RelatedLayerId.HasValue)
        {
            await EnsureDestinationFieldsLoadedAsync(row.RelatedLayerId.Value, _generation);
        }

        await ReportCountsAsync();
    }

    private Task OnOriginFieldSelectChangedAsync(LayerRelationshipDraftRow row, ChangeEventArgs e)
    {
        var raw = e.Value?.ToString() ?? string.Empty;
        row.CustomOriginFieldMode = string.Equals(raw, CustomOptionValue, StringComparison.Ordinal);
        if (!row.CustomOriginFieldMode)
        {
            row.OriginField = string.IsNullOrWhiteSpace(raw) ? null : raw;
        }

        return ReportCountsAsync();
    }

    private Task OnDestinationFieldSelectChangedAsync(LayerRelationshipDraftRow row, ChangeEventArgs e)
    {
        var raw = e.Value?.ToString() ?? string.Empty;
        row.CustomDestinationFieldMode = string.Equals(raw, CustomOptionValue, StringComparison.Ordinal);
        if (!row.CustomDestinationFieldMode)
        {
            row.DestinationField = string.IsNullOrWhiteSpace(raw) ? null : raw;
        }

        return ReportCountsAsync();
    }

    public ValueTask DisposeAsync()
    {
        _generation++;
        _disposed = true;
        return _numberCheck?.DisposeAsync() ?? ValueTask.CompletedTask;
    }

    private void ClearOutcome()
    {
        if (!_isSentListUnread || _result?.Succeeded == true) _result = null;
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
        if (Layer is null || _saving || NumberCheck.Running) return;
        var generation = _generation;
        var layerId = Layer.LayerId;
        ClearOutcome();
        if (!await NumberCheck.PassesAsync(_formElement) || generation != _generation) return;
        var submitted = CurrentRelationships();

        await Notifications.RunGuardedAsync(
            () => SendRelationshipsAsync(layerId, submitted, generation),
            setBusy: busy =>
            {
                if (generation == _generation)
                {
                    _saving = busy;
                    _ = ReportCountsAsync();
                    StateHasChanged();
                }
            },
            failureMessage: "Couldn't save relationships");

        if (generation == _generation) await ReportCountsAsync();
    }

    // The server replaces the whole list without a version check, so the stored list is read and compared first.
    private async Task SendRelationshipsAsync(int layerId, ConsoleLayerRelationship[] submitted, long generation)
    {
        await ReadStoredListAsync(layerId, generation);
        if (generation != _generation) return;
        if (_isStoredListUnreadable || _listChange is not null || ChangedValues == 0)
        {
            _refusal = DescribeRefusal();
            return;
        }

        if (!CurrentRelationships().SequenceEqual(submitted))
        {
            _refusal = SaveRefusal.EditedMeanwhile(() => ChangedFields);
            return;
        }

        _knownLists = [_knownLists[0], submitted];
        _isSentListUnread = true;
        var result = await LayerRelationships.SetRelationshipsAsync(layerId, submitted);
        if (generation != _generation) return;
        _result = result;
        if (result.Succeeded) TakeOverSavedList(submitted, result.Stored);
        await ReadStoredListAsync(layerId, generation);
        if (generation != _generation) return;
        if (_isStoredListUnreadable)
        {
            _result = result with { Detail = $"{result.Detail} The stored list could not be read again." };
            if (result.Stored is { Count: > 0 } answered && !RelationshipListMerge.HasSameRows(answered, submitted)) await FollowStoredListAsync(answered, generation);
        }

        await LoadRelatedLayerFieldsAsync(generation);
    }

    private void TakeOverSavedList(ConsoleLayerRelationship[] submitted, IReadOnlyList<ConsoleLayerRelationship>? answered)
    {
        var stored = Normalize(answered is not null && RelationshipListMerge.HasSameRows(answered, submitted) ? answered : submitted);
        RelationshipListMerge.TakeOver(_rows, [submitted], stored);
        foreach (var row in _rows) row.ChangedElsewhere = null;
        _knownLists = [stored];
    }

    private static ConsoleLayerRelationship[] Normalize(IReadOnlyList<ConsoleLayerRelationship> relationships) =>
        LayerRelationshipDraftRow.FromList(relationships).Select(row => row.ToModel()).ToArray();

    private SaveRefusal DescribeRefusal()
    {
        if (_isStoredListUnreadable)
        {
            return new("Nothing was saved. The stored relationships could not be read before the save. Try again.", () => _isStoredListUnreadable);
        }

        return _listChange is null
            ? new(SaveRefusal.NoChanges, () => ChangedValues == 0)
            : new("Nothing was saved, because the stored list had changed.", () => _listChange is not null);
    }

    private async Task ReadStoredListAsync(int layerId, long generation)
    {
        var relationships = await LayerRelationships.GetRelationshipsAsync(layerId);
        if (generation != _generation) return;
        _isStoredListUnreadable = !relationships.Bound;
        if (_isStoredListUnreadable) return;

        _relationships = relationships;
        await FollowStoredListAsync(relationships.Relationships, generation);
    }

    private async Task FollowStoredListAsync(IReadOnlyList<ConsoleLayerRelationship> relationships, long generation)
    {
        var stored = Normalize(relationships);
        _listChange = RelationshipListMerge.TakeOver(_rows, _knownLists, stored);
        _knownLists = [stored];
        _isSentListUnread = false;
        if (_result?.State == ConsoleWriteOutcome.UnverifiedState) _result = _result with { Detail = SaveRefusal.ReadAgainDetail };
        if (_listChange is not null) await LoadRelatedLayerFieldsAsync(generation);
    }

    private ConsoleLayerRelationship[] CurrentRelationships() => _rows.Select(row => row.ToModel()).ToArray();

    private async Task LoadServiceRelationshipIdsAsync(int layerId, long generation)
    {
        var lookup = new LayerRelationshipServiceIds(
            LayerRelationships, ServiceProvider.GetService<IOperateTransitionDataSource>());
        var ids = await lookup.LoadOtherLayerIdsAsync(Services, layerId);
        if (generation != _generation) return;
        _otherServiceRelationshipIds = ids;
    }

    private int? NextEsriRelationshipId() =>
        _otherServiceRelationshipIds is { } usedIds
            ? LayerRelationshipDraftRow.NextFreeEsriId(_rows, usedIds)
            : null;

    private bool IsForeignKeyInRows(ConsoleLayerForeignKeySuggestion fk) =>
        _rows.Any(row =>
            row.RelatedLayerId == fk.EffectiveRelatedLayerId
            && string.Equals(row.OriginField, fk.OriginField, StringComparison.OrdinalIgnoreCase)
            && string.Equals(row.DestinationField, fk.DestinationField, StringComparison.OrdinalIgnoreCase));

    private static string FormatForeignKeyTarget(ConsoleLayerForeignKeySuggestion fk) =>
        LayerRelationshipDraftRow.FormatForeignKeyTarget(fk);

    private static string NormalizeRole(string? role) => LayerRelationshipDraftRow.NormalizeRole(role);

    private static string NormalizeCardinality(string? cardinality) => LayerRelationshipDraftRow.NormalizeCardinality(cardinality);

    private async Task ReportCountsAsync()
    {
        if (_disposed) return;
        var unsaved = ChangedFields;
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
}
