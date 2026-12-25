using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Pages;

public partial class StudioFormBuilderPage
{
    private long _layerFieldsRead;

    private async Task LoadLayerFieldsForVisitAsync(long visit)
    {
        var read = ++_layerFieldsRead;
        _layerFields = [];
        _layerFieldsDetail = null;
        _layerFieldsLoading = LayerFieldsOp is not null && !string.IsNullOrWhiteSpace(_editor?.ServiceId);
        if (!_layerFieldsLoading)
        {
            return;
        }

        var result = await ReadTargetFieldsAsync(LayerFieldsOp!, _editor!);
        if (visit != _viewGeneration || read != _layerFieldsRead)
        {
            return;
        }

        _layerFieldsLoading = false;
        _layerFields = result.Bound ? result.Fields : [];
        _layerFieldsDetail = result is { Bound: true, Fields.Count: 0 } ? "Target layer reported no editable columns." : result.Detail;
    }

    // The form's target names a layer by its position in the service. The fields are read by the server-wide id.
    private async Task<ConsoleLayerFields> ReadTargetFieldsAsync(IConsoleLayerFieldsOperation operation, StudioFormEditorState form)
    {
        if (PublicationNav is not { } navigation
            || Services.GetService<IHonuaConsoleContentClient>() is not { } content
            || ServiceLayerIndex.From(form.LayerId) is not { } index)
        {
            return ConsoleLayerFields.Unbound("The target layer could not be looked up.");
        }

        try
        {
            var target = await new ServiceLayerLookup(navigation, content).ReadAsync(new(form.ServiceId.Trim(), index));
            return target.StorageLayerId is { } id ? await operation.GetFieldsAsync(id) : ConsoleLayerFields.Unbound(target.Problem);
        }
        catch
        {
            return ConsoleLayerFields.Unbound("Could not load layer schema columns from honua-server.");
        }
    }

    private Task RefreshLayerSchemaAsync() => LoadLayerFieldsForVisitAsync(_viewGeneration);

    private Task OnTargetChangedAsync()
    {
        OnEdit();
        return LoadLayerFieldsForVisitAsync(_viewGeneration);
    }
}
