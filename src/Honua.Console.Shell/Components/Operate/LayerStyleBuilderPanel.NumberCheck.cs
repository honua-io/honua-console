using Honua.Console.Shell.Models;
using Microsoft.AspNetCore.Components;

namespace Honua.Console.Shell.Components.Operate;

public partial class LayerStyleBuilderPanel
{
    private readonly Dictionary<string, ElementReference> _layerElements = new(StringComparer.Ordinal);

    private NumberFields? _numberFields;
    private bool _checkingNumbers;
    private string? _numberCheckError;
    private NumberInputErrors? _numberErrors;

    private NumberFields NumberFields => _numberFields ??= new(JS);

    private async Task<bool> CheckNumbersAsync(OperateLayerStyleOverride layer)
    {
        DismissNumberErrors();
        if (layer.DrawingUnread || !DraftFor(layer).Drawing.OffersClassBreaks) return true;
        var generation = _resourceGeneration;
        _checkingNumbers = true;
        var names = await NumberFields.CommitAsync()
            ? await NumberFields.Validity.FindFieldsToCorrectAsync(_layerElements[layer.LayerId], ClearableNumberInput.NameAttribute)
            : null;
        if (generation != _resourceGeneration) return false;
        _checkingNumbers = false;
        if (names is []) return true;
        _numberErrors = new(names ?? [], DismissNumberErrors);
        _numberCheckError = names is null
            ? "The number fields could not be checked, so nothing was saved. Try again."
            : "Nothing was saved. Correct the marked number fields.";
        return false;
    }

    private void DismissNumberErrors()
    {
        if (_numberCheckError is null) return;
        _numberErrors = null;
        _numberCheckError = null;
        StateHasChanged();
    }
}
