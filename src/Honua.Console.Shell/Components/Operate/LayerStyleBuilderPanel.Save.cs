using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.Shell.Components.Operate;

public partial class LayerStyleBuilderPanel
{
    private bool _readingDrawing;
    private bool _nothingToSave;
    private OperateLayerStyleOverrideSaveResult? _saveResult;

    private async Task SaveLayerAsync(OperateLayerStyleOverride layer)
    {
        var generation = _resourceGeneration;
        _saveResult = null;
        _nothingToSave = false;
        if (!await CheckNumbersAsync(layer) || generation != _resourceGeneration) return;
        var popup = PopupValue(layer.LayerId);
        var drawing = DrawingValue(layer.LayerId);
        var edit = new OperateLayerStyleOverrideEdit(
            ResourceId,
            layer.LayerId,
            PopupInfoJson: popup == (layer.PopupInfoJson ?? string.Empty) ? null : popup,
            DrawingInfoJson: drawing == layer.DrawingBaselineJson ? null : drawing);
        _nothingToSave = edit is { PopupInfoJson: null, DrawingInfoJson: null };
        if (_nothingToSave)
        {
            return;
        }

        await Notifications.RunGuardedAsync(
            () => ExecuteSaveAsync(edit, generation),
            setBusy: SavingBusySetter(generation),
            failureMessage: "Couldn't save style override");

        if (generation == _resourceGeneration)
        {
            await NotifyCountsAsync();
        }
    }

    private async Task ExecuteSaveAsync(OperateLayerStyleOverrideEdit edit, long generation)
    {
        var result = await OverrideData.SaveOverrideAsync(edit);
        if (generation != _resourceGeneration) return;
        _saveResult = result;
        if (!result.Succeeded)
        {
            if (!result.PopupSaved) return;
            edit = edit with { DrawingInfoJson = null };
        }

        if (_drafts.TryGetValue(edit.LayerId, out var draft) && draft.RawDrawingJson == edit.DrawingInfoJson) draft.DrawingMemory.ForgetReplaced();
        _overrides = _overrides with
        {
            Layers = _overrides.Layers.Select(current => current.LayerId == edit.LayerId
                ? AfterSave(current, edit)
                : current).ToArray()
        };
        if (result.Succeeded && FindLayer(edit.LayerId) is { } saved)
        {
            if (saved.DrawingUnread) await ReadDrawingAsync(saved);
            else ReseedClearedDrawing(saved);
        }
    }

    private static OperateLayerStyleOverride AfterSave(OperateLayerStyleOverride layer, OperateLayerStyleOverrideEdit edit)
    {
        var drawing = edit.DrawingInfoJson ?? layer.DrawingInfoJson;
        return layer with
        {
            PopupInfoJson = edit.PopupInfoJson ?? layer.PopupInfoJson,
            DrawingInfoJson = drawing,
            DrawingUnread = edit.DrawingInfoJson is null
                ? layer.DrawingUnread
                : string.IsNullOrWhiteSpace(drawing) && string.IsNullOrWhiteSpace(layer.ServedDrawingInfoJson)
        };
    }

    private OperateLayerStyleOverride? FindLayer(string layerId) => _overrides.Layers.FirstOrDefault(layer => layer.LayerId == layerId);

    private async Task ReadDrawingAsync(OperateLayerStyleOverride layer)
    {
        var generation = _resourceGeneration;
        _readingDrawing = true;
        try
        {
            var read = await OverrideData.GetOverridesAsync(ResourceId);
            if (generation != _resourceGeneration
                || read.Layers.FirstOrDefault(current => current.LayerId == layer.LayerId) is not { DrawingUnread: false } found
                || FindLayer(layer.LayerId) is not { } shown)
            {
                return;
            }

            var known = shown with
            {
                DrawingInfoJson = found.DrawingInfoJson,
                ServedDrawingInfoJson = found.ServedDrawingInfoJson,
                DrawingUnread = false
            };
            _overrides = _overrides with { Layers = _overrides.Layers.Select(current => current.LayerId == layer.LayerId ? known : current).ToArray() };
            ReseedClearedDrawing(known);
            await NotifyCountsAsync();
        }
        finally
        {
            if (generation == _resourceGeneration) _readingDrawing = false;
        }
    }

    // A layer without a drawing of its own shows the served one again.
    private void ReseedClearedDrawing(OperateLayerStyleOverride layer)
    {
        if (!_drafts.TryGetValue(layer.LayerId, out var draft) || !string.IsNullOrWhiteSpace(draft.RawDrawingJson))
        {
            return;
        }

        var reseeded = CreateDraft(layer);
        draft.RawDrawingJson = reseeded.RawDrawingJson;
        ReplaceDrawing(draft, reseeded.Drawing);
        draft.DrawingJsonError = reseeded.DrawingJsonError;
    }

    private Action<bool> SavingBusySetter(long generation) => busy =>
    {
        if (generation != _resourceGeneration) return;
        _saving = busy;
        EmitCountsSynchronously();
        StateHasChanged();
    };
}
