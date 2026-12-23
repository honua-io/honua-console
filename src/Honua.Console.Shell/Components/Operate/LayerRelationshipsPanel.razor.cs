using System.Globalization;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Components.Operate;

public partial class LayerRelationshipsPanel
{
    private const string CustomOptionValue = "__custom__";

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
    private ConsoleLayerRelationships _relationships = ConsoleLayerRelationships.Unbound("Loading…");
    private ConsoleLayerForeignKeys _foreignKeys = ConsoleLayerForeignKeys.Unsupported();
    private IReadOnlyList<ConsoleLayerField> _availableFields = [];
    private readonly Dictionary<int, IReadOnlyList<ConsoleLayerField>> _relatedLayerFields = new();
    private readonly HashSet<int> _otherServiceRelationshipIds = new();
    private bool _serviceRelationshipIdsComplete = true;
    private readonly List<LayerRelationshipDraftRow> _rows = new();
    private ConsoleLayerRelationship[] _baseline = [];
    private ConsoleSetRelationshipsResult? _result;
    private int _lastReportedUnsaved = -1;
    private int _lastReportedPending = -1;

    private IReadOnlyList<CatalogLayerChoice> CatalogLayerChoices => BuildCatalogChoices();

    private int ChangedFields => LayerRelationshipDraftRow.CountChanges(_rows, _baseline);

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
        _baseline = [];
        _result = null;
        _saving = false;
        _relationships = ConsoleLayerRelationships.Unbound("Loading…");
        _foreignKeys = ConsoleLayerForeignKeys.Unsupported();
        _relatedLayerFields.Clear();
        _otherServiceRelationshipIds.Clear();
        _serviceRelationshipIdsComplete = true;
    }

    private async Task LoadLayerRelationshipsAsync(int layerId, long generation)
    {
        try
        {
            var relationships = await LayerRelationships.GetRelationshipsAsync(layerId);
            if (generation != _generation) return;
            _relationships = relationships;
            if (!relationships.Bound) return;

            _rows.AddRange(relationships.Relationships.Select(LayerRelationshipDraftRow.From));
            _baseline = _rows.Select(row => row.ToModel()).ToArray();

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

    private async Task OnCustomRelatedLayerChangedAsync(LayerRelationshipDraftRow row)
    {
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

    private async Task SaveAsync()
    {
        if (Layer is null || _saving) return;
        var generation = _generation;
        var layerId = Layer.LayerId;
        var payload = _rows.Select(row => row.ToModel()).ToArray();
        _result = null;

        await Notifications.RunGuardedAsync(
            () => PersistAndRefreshRelationshipsAsync(layerId, payload, generation),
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

    private async Task PersistAndRefreshRelationshipsAsync(int layerId, ConsoleLayerRelationship[] payload, long generation)
    {
        var result = await LayerRelationships.SetRelationshipsAsync(layerId, payload);
        if (generation != _generation) return;
        _result = result;
        if (!result.Succeeded) { await ReportCountsAsync(); return; }

        var relationships = await LayerRelationships.GetRelationshipsAsync(layerId);
        if (generation != _generation) return;
        _relationships = relationships;
        if (!relationships.Bound) { await ReportCountsAsync(); return; }

        var savedRows = relationships.Relationships.Select(LayerRelationshipDraftRow.From).ToArray();
        if (_rows.Select(row => row.ToModel()).SequenceEqual(payload))
        {
            _rows.Clear();
            _rows.AddRange(savedRows);
        }

        _baseline = savedRows.Select(row => row.ToModel()).ToArray();
        await ReportCountsAsync();
    }

    private async Task LoadServiceRelationshipIdsAsync(int layerId, long generation)
    {
        var lookup = new LayerRelationshipServiceIds(
            LayerRelationships, ServiceProvider.GetService<IOperateTransitionDataSource>());
        var result = await lookup.LoadOtherLayerIdsAsync(Services, layerId);
        if (generation != _generation) return;
        _otherServiceRelationshipIds.UnionWith(result.UsedIds);
        _serviceRelationshipIdsComplete = result.Complete;
    }

    private int? NextEsriRelationshipId() =>
        _serviceRelationshipIdsComplete
            ? LayerRelationshipDraftRow.NextFreeEsriId(_rows, _otherServiceRelationshipIds)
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
