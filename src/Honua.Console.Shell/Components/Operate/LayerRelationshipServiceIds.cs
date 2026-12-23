using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.Shell.Components.Operate;

// Collects GeoServices relationship ids already declared on other layers of the same service(s).
// Returns null when any service layer list or sibling relationship read is incomplete.
internal sealed class LayerRelationshipServiceIds(
    IConsoleLayerRelationshipsOperation relationships,
    IOperateTransitionDataSource? operateData)
{
    public async Task<HashSet<int>?> LoadOtherLayerIdsAsync(
        IReadOnlyList<OperateServiceDetail>? services,
        int currentLayerId)
    {
        var usedIds = new HashSet<int>();
        if (services is not { Count: > 0 }) return usedIds;

        var siblingIds = await ResolveSiblingLayerIdsAsync(services, currentLayerId);
        if (siblingIds is null) return null;

        foreach (var siblingId in siblingIds)
        {
            var sibling = await relationships.GetRelationshipsAsync(siblingId);
            if (!sibling.Bound) return null;

            usedIds.UnionWith(
                sibling.Relationships.Where(r => r.EsriRelationshipId.HasValue).Select(r => r.EsriRelationshipId!.Value));
        }

        return usedIds;
    }

    private async Task<int[]?> ResolveSiblingLayerIdsAsync(
        IReadOnlyList<OperateServiceDetail> services,
        int currentLayerId)
    {
        var ids = new HashSet<int>();
        foreach (var service in services)
        {
            var layers = await LoadCompleteServiceLayersAsync(service);
            if (layers is null) return null;

            ids.UnionWith(layers.Where(layer => layer.LayerId != currentLayerId).Select(layer => layer.LayerId));
        }

        return ids.ToArray();
    }

    private async Task<IReadOnlyList<OperateServiceLayer>?> LoadCompleteServiceLayersAsync(
        OperateServiceDetail service)
    {
        if (service.ReportedLayerCount is not { } total || total <= service.Layers.Count)
        {
            return service.Layers;
        }

        if (operateData is null) return null;

        var full = await operateData.FindServiceAsync(service.Name);
        return full is not null && full.Layers.Count >= total ? full.Layers : null;
    }
}
