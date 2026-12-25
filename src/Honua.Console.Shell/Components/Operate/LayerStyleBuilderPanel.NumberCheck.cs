using Honua.Console.Shell.Models;
using Microsoft.AspNetCore.Components;

namespace Honua.Console.Shell.Components.Operate;

public partial class LayerStyleBuilderPanel
{
    private readonly Dictionary<string, ElementReference> _layerElements = new(StringComparer.Ordinal);

    private NumberFormCheck? _numberCheck;

    private NumberFormCheck NumberCheck => _numberCheck ??= new(JS, StateHasChanged);

    private async Task<bool> CheckNumbersAsync(OperateLayerStyleOverride layer)
    {
        if (!layer.DrawingUnread && DraftFor(layer).Drawing.OffersClassBreaks)
        {
            return await NumberCheck.PassesAsync(_layerElements[layer.LayerId]);
        }

        NumberCheck.Reset();
        return true;
    }
}
