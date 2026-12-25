using Honua.Console.Shell.Interop;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Components.Operate;

public partial class LayerStyleBuilderPanel : IAsyncDisposable
{
    [CascadingParameter] public ConsolePublicationLayerContext? PublicationContext { get; set; }

    [Parameter, EditorRequired] public string ResourceId { get; set; } = string.Empty;

    [Parameter] public string? GeometryType { get; set; }

    [Parameter] public IReadOnlyList<ConsoleLayerField>? Fields { get; set; }

    [Parameter] public EventCallback<int> UnsavedCountChanged { get; set; }

    [Parameter] public EventCallback<int> PendingCountChanged { get; set; }

    [Parameter] public EventCallback<OperateLayerStyleOverrideView> OverridesLoaded { get; set; }

    [Parameter] public bool StandalonePageChrome { get; set; }

    private bool _loading = true;
    private bool _saving;
    private string? _loadedResourceId;
    private long _resourceGeneration;
    private long _loadGeneration;
    private StudioMapStyleCatalog _catalog = StudioMapStyleCatalog.Empty;
    private OperateLayerStyleOverrideView _overrides = new(string.Empty, []);
    private IReadOnlyList<ConsoleLayerField> _fetchedFields = [];
    private int _lastReportedUnsaved = -1;
    private int _lastReportedPending = -1;

    private readonly Dictionary<string, LayerStyleDraft> _drafts = new(StringComparer.Ordinal);

    private string? EffectiveGeometryType =>
        !string.IsNullOrWhiteSpace(GeometryType)
            ? GeometryType
            : !string.IsNullOrWhiteSpace(_overrides.GeometryType)
                ? _overrides.GeometryType
                : PublicationContext?.Selection?.GeometryType;

    private IReadOnlyList<ConsoleLayerField> EffectiveFields =>
        Fields is { Count: > 0 } supplied ? supplied : _fetchedFields;

    private IReadOnlyList<ConsoleLayerField> AttributeFields =>
        EffectiveFields.Where(LayerStyleJsonCodec.IsAttributeField).ToArray();

    private IReadOnlyList<ConsoleLayerField> NumericFields
    {
        get
        {
            var attrs = AttributeFields;
            var numeric = attrs.Where(LayerStyleJsonCodec.IsNumericField).ToArray();
            return numeric.Length > 0 ? numeric : attrs;
        }
    }

    private int ChangedFieldCount => _overrides.Layers.Sum(layer =>
        (PopupValue(layer.LayerId) != (layer.PopupInfoJson ?? string.Empty) ? 1 : 0) +
        (DrawingValue(layer.LayerId) != layer.DrawingBaselineJson ? 1 : 0));

    private int PendingOperationCount => (_loading ? 1 : 0) + (_saving ? 1 : 0);

    protected override async Task OnParametersSetAsync()
    {
        if (!string.Equals(_loadedResourceId, ResourceId, StringComparison.Ordinal))
        {
            ResetResourceState();
            await LoadAsync();
            return;
        }

        SyncExternalMetadataIntoDrafts();
    }

    public ValueTask DisposeAsync()
    {
        _resourceGeneration++;
        _loadGeneration++;
        return _numberFields?.DisposeAsync() ?? ValueTask.CompletedTask;
    }

    private void ResetResourceState()
    {
        _loadedResourceId = ResourceId;
        _resourceGeneration++;
        _overrides = new(ResourceId, []);
        _catalog = StudioMapStyleCatalog.Empty;
        _drafts.Clear();
        _fetchedFields = [];
        _saving = false;
        _checkingNumbers = false;
        _readingDrawing = false;
        _saveResult = null;
        _nothingToSave = false;
        DismissNumberErrors();
    }

    private async Task LoadAsync()
    {
        var generation = ++_loadGeneration;
        var resourceId = ResourceId;
        var publication = StandalonePageChrome ? PublicationContext : null;
        var attempt = publication?.BeginRead(resourceId);

        _loading = true;
        await NotifyCountsAsync();

        var catalog = await StyleCatalog.GetStyleCatalogAsync();
        if (generation != _loadGeneration) return;

        var overrides = await OverrideData.GetOverridesAsync(resourceId);
        if (generation != _loadGeneration) return;

        _catalog = catalog;
        _overrides = overrides;
        if (attempt is { } read) publication!.CompleteStyleRead(read, overrides);

        await TryFetchLayerFieldsAsync(overrides, generation);
        if (generation != _loadGeneration) return;

        RebuildDrafts();
        _loading = false;
        if (OverridesLoaded.HasDelegate)
        {
            await OverridesLoaded.InvokeAsync(_overrides);
        }

        await NotifyCountsAsync();
    }

    private async Task TryFetchLayerFieldsAsync(OperateLayerStyleOverrideView overrides, long generation)
    {
        if ((Fields is not null && Fields.Count > 0)
            || overrides.BindingState is not null
            || overrides.LayerId is not { } numericLayerId
            || Services.GetService<IConsoleLayerFieldsOperation>() is not { } fieldsOp)
        {
            return;
        }

        try
        {
            var loadedFields = await fieldsOp.GetFieldsAsync(numericLayerId);
            if (generation == _loadGeneration && loadedFields.Bound)
            {
                _fetchedFields = loadedFields.Fields;
            }
        }
        catch
        {
            // Fields enhance visual dropdowns; style authoring stays usable if fields fail to load.
        }
    }

    private void RebuildDrafts()
    {
        _drafts.Clear();
        foreach (var layer in _overrides.Layers)
        {
            _drafts[layer.LayerId] = CreateDraft(layer);
        }
    }

    private void SyncExternalMetadataIntoDrafts()
    {
        var effectiveGeometry = EffectiveGeometryType;
        var attrFields = AttributeFields;

        foreach (var layer in _overrides.Layers)
        {
            if (!_drafts.TryGetValue(layer.LayerId, out var draft))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(effectiveGeometry))
            {
                if (draft.Drawing.GeometryKind != LayerStyleJsonCodec.ClassifyGeometry(effectiveGeometry))
                {
                    ReplaceDrawing(draft, LayerStyleJsonCodec.ParseDrawingInfo(draft.Drawing.SourceJson, effectiveGeometry, EffectiveFields).Model);
                }
            }

            if (attrFields.Count > 0)
            {
                SyncDraftFields(draft, attrFields);
            }
        }
    }

    private static void SyncDraftFields(LayerStyleDraft draft, IReadOnlyList<ConsoleLayerField> attrFields)
    {
        if (draft.Drawing.RendererType != LayerRendererType.UniqueValue && string.IsNullOrWhiteSpace(draft.Drawing.UniqueValueField))
        {
            draft.Drawing.UniqueValueField = attrFields[0].Name;
        }

        if (!draft.Drawing.Labels.Enabled && string.IsNullOrWhiteSpace(draft.Drawing.Labels.FieldName))
        {
            draft.Drawing.Labels.FieldName = attrFields[0].Name;
        }

        if (draft.Drawing.RendererType != LayerRendererType.ClassBreaks && string.IsNullOrWhiteSpace(draft.Drawing.ClassBreaksField))
        {
            var num = attrFields.FirstOrDefault(LayerStyleJsonCodec.IsNumericField);
            draft.Drawing.ClassBreaksField = (num ?? attrFields[0]).Name;
        }

        AppendUnseenPopupFields(draft.Popup, attrFields);
    }

    private static void AppendUnseenPopupFields(LayerPopupStyleModel popup, IReadOnlyList<ConsoleLayerField> attrFields)
    {
        var hadExplicit = popup.FieldInfos.Count > 0;
        var seen = popup.FieldInfos.Select(f => f.FieldName).ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var field in attrFields)
        {
            if (seen.Contains(field.Name)) continue;
            popup.FieldInfos.Add(new LayerPopupFieldModel
            {
                FieldName = field.Name,
                Label = string.IsNullOrWhiteSpace(field.Alias) ? field.Name : field.Alias,
                Visible = !hadExplicit && !field.Hidden
            });
        }
    }

    private LayerStyleDraft CreateDraft(OperateLayerStyleOverride layer)
    {
        var rawPopup = layer.PopupInfoJson ?? string.Empty;
        var rawDrawing = layer.DrawingBaselineJson;
        var drawingParsed = LayerStyleJsonCodec.ParseDrawingInfo(rawDrawing, EffectiveGeometryType, EffectiveFields);
        var popupParsed = LayerStyleJsonCodec.ParsePopupInfo(rawPopup, EffectiveFields);

        return new LayerStyleDraft
        {
            RawPopupJson = rawPopup,
            RawDrawingJson = rawDrawing,
            Drawing = drawingParsed.Model,
            Popup = popupParsed.Model,
            DrawingJsonError = drawingParsed.IsValidJson ? null : drawingParsed.ErrorMessage,
            PopupJsonError = popupParsed.IsValidJson ? null : popupParsed.ErrorMessage
        };
    }

    private LayerStyleDraft DraftFor(OperateLayerStyleOverride layer)
    {
        if (!_drafts.TryGetValue(layer.LayerId, out var draft))
        {
            draft = CreateDraft(layer);
            _drafts[layer.LayerId] = draft;
        }

        return draft;
    }

    private string PopupValue(string layerId) =>
        _drafts.TryGetValue(layerId, out var draft) ? draft.RawPopupJson : string.Empty;

    private string DrawingValue(string layerId) =>
        _drafts.TryGetValue(layerId, out var draft) ? draft.RawDrawingJson : string.Empty;

    private Task CommitDrawingVisualEditAsync(LayerStyleDraft draft)
    {
        var serialized = LayerStyleJsonCodec.SerializeDrawingInfo(draft.Drawing);
        draft.RawDrawingJson = serialized;
        draft.Drawing.SourceJson = serialized;
        DismissNumberErrors();
        draft.DrawingJsonError = null;
        return NotifyCountsAsync();
    }

    private Task SelectRendererTypeAsync(LayerStyleDraft draft, LayerRendererType type)
    {
        var source = draft.Drawing.SourceJson;
        draft.DrawingMemory.Remember(source);
        if (draft.DrawingMemory.RestoreRenderer(source, type) is not { } restored)
        {
            return RestoreDrawingAsync(draft, StartRenderer(draft, type));
        }

        if (draft.Drawing.RendererType == type) return Task.CompletedTask;
        draft.DrawingMemory.ForgetReplaced();
        return RestoreDrawingAsync(draft, restored);
    }

    private Task ReplaceRendererAsync(LayerStyleDraft draft)
    {
        draft.DrawingMemory.Remember(draft.Drawing.SourceJson);
        return RestoreDrawingAsync(draft, StartRenderer(draft, LayerRendererType.Simple));
    }

    private static string StartRenderer(LayerStyleDraft draft, LayerRendererType type)
    {
        var drawing = draft.Drawing;
        draft.DrawingMemory.MarkReplaced(drawing.SourceJson);
        drawing.RendererType = type;
        drawing.UnmodeledRendererType = null;
        drawing.SimpleSymbol = LayerStyleJsonCodec.CreateSymbolForMissing(drawing.GeometryKind);
        var seed = LayerStyleJsonCodec.CreateDefaultSymbol(drawing.GeometryKind, LayerStyleJsonCodec.PaletteColor(0));
        if (type == LayerRendererType.UniqueValue && drawing.UniqueValues.Count == 0)
        {
            drawing.UniqueValues.Add(new LayerUniqueValueRow { Value = string.Empty, Label = "Category 1", Symbol = seed });
        }
        else if (type == LayerRendererType.ClassBreaks && drawing.ClassBreaks.Count == 0)
        {
            drawing.ClassBreaksMinValue = 0;
            drawing.ClassBreaks.Add(new LayerClassBreakRow { MinValue = 0, MaxValue = 100, Label = LayerStyleJsonCodec.RangeLabel(0, 100), Symbol = seed });
        }

        return LayerStyleJsonCodec.SerializeDrawingInfo(drawing);
    }

    private Task EnableLabelsAsync(LayerStyleDraft draft)
    {
        if (draft.DrawingMemory.RestoreLabels(draft.Drawing.SourceJson) is { } restored)
        {
            return RestoreDrawingAsync(draft, restored);
        }

        draft.Drawing.Labels.Enabled = true;
        return CommitDrawingVisualEditAsync(draft);
    }

    private Task DisableLabelsAsync(LayerStyleDraft draft)
    {
        draft.DrawingMemory.Remember(draft.Drawing.SourceJson);
        draft.Drawing.Labels.Enabled = false;
        return CommitDrawingVisualEditAsync(draft);
    }

    private Task RestoreDrawingAsync(LayerStyleDraft draft, string drawingInfoJson)
    {
        draft.RawDrawingJson = drawingInfoJson;
        ReplaceDrawing(draft, LayerStyleJsonCodec.ParseDrawingInfo(drawingInfoJson, EffectiveGeometryType, EffectiveFields).Model);
        draft.DrawingJsonError = null;
        return NotifyCountsAsync();
    }

    private void ReplaceDrawing(LayerStyleDraft draft, LayerDrawingStyleModel drawing)
    {
        DismissNumberErrors();
        draft.Drawing = drawing;
    }

    private Task CommitPopupVisualEditAsync(LayerStyleDraft draft)
    {
        var serialized = LayerStyleJsonCodec.SerializePopupInfo(draft.Popup);
        draft.RawPopupJson = serialized;
        draft.Popup.SourceJson = serialized;
        draft.PopupJsonError = null;
        return NotifyCountsAsync();
    }

    private Task SetRawPopup(OperateLayerStyleOverride layer, ChangeEventArgs e)
    {
        var draft = DraftFor(layer);
        var raw = e.Value?.ToString() ?? string.Empty;
        draft.RawPopupJson = raw;
        var parsed = LayerStyleJsonCodec.ParsePopupInfo(raw, EffectiveFields);
        if (parsed.IsValidJson)
        {
            draft.Popup = parsed.Model;
            draft.PopupJsonError = null;
        }
        else
        {
            draft.PopupJsonError = parsed.ErrorMessage;
        }

        return NotifyCountsAsync();
    }

    private Task SetRawDrawing(OperateLayerStyleOverride layer, ChangeEventArgs e)
    {
        var draft = DraftFor(layer);
        var raw = e.Value?.ToString() ?? string.Empty;
        draft.RawDrawingJson = raw;
        var parsed = LayerStyleJsonCodec.ParseDrawingInfo(raw, EffectiveGeometryType, EffectiveFields);
        if (parsed.IsValidJson)
        {
            draft.DrawingMemory.Remember(draft.Drawing.SourceJson);
            draft.DrawingMemory.ForgetReplaced();
            if (string.IsNullOrWhiteSpace(raw)) draft.DrawingMemory = new();
            ReplaceDrawing(draft, parsed.Model);
            draft.DrawingJsonError = null;
        }
        else
        {
            draft.DrawingJsonError = parsed.ErrorMessage;
        }

        return NotifyCountsAsync();
    }

    private void EmitCountsSynchronously()
    {
        var unsaved = ChangedFieldCount;
        if (unsaved != _lastReportedUnsaved)
        {
            _lastReportedUnsaved = unsaved;
            if (UnsavedCountChanged.HasDelegate) _ = UnsavedCountChanged.InvokeAsync(unsaved);
        }

        var pending = PendingOperationCount;
        if (pending != _lastReportedPending)
        {
            _lastReportedPending = pending;
            if (PendingCountChanged.HasDelegate) _ = PendingCountChanged.InvokeAsync(pending);
        }
    }

    private async Task NotifyCountsAsync()
    {
        var unsaved = ChangedFieldCount;
        if (unsaved != _lastReportedUnsaved)
        {
            _lastReportedUnsaved = unsaved;
            if (UnsavedCountChanged.HasDelegate) await UnsavedCountChanged.InvokeAsync(unsaved);
        }

        var pending = PendingOperationCount;
        if (pending != _lastReportedPending)
        {
            _lastReportedPending = pending;
            if (PendingCountChanged.HasDelegate) await PendingCountChanged.InvokeAsync(pending);
        }
    }
}
