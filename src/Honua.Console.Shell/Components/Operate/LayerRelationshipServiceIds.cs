using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.Shell.Components.Operate;

internal readonly record struct ServiceRelationshipIdLookup(HashSet<int> UsedIds, bool Complete);

// Collects GeoServices relationship ids already declared on other layers of the same service(s).
internal sealed class LayerRelationshipServiceIds(
    IConsoleLayerRelationshipsOperation relationships,
    IOperateTransitionDataSource? operateData)
{
    public async Task<ServiceRelationshipIdLookup> LoadOtherLayerIdsAsync(
        IReadOnlyList<OperateServiceDetail>? services,
        int currentLayerId)
    {
        var usedIds = new HashSet<int>();
        if (services is not { Count: > 0 }) return new(usedIds, Complete: true);

        var (siblingIds, complete) = await ResolveSiblingLayerIdsAsync(services, currentLayerId);
        foreach (var siblingId in siblingIds)
        {
            var sibling = await relationships.GetRelationshipsAsync(siblingId);
            if (!sibling.Bound)
            {
                complete = false;
                continue;
            }

            usedIds.UnionWith(
                sibling.Relationships.Where(r => r.EsriRelationshipId.HasValue).Select(r => r.EsriRelationshipId!.Value));
        }

        return new(usedIds, complete);
    }

    private async Task<(int[] LayerIds, bool Complete)> ResolveSiblingLayerIdsAsync(
        IReadOnlyList<OperateServiceDetail> services,
        int currentLayerId)
    {
        var ids = new HashSet<int>();
        var complete = true;
        foreach (var service in services)
        {
            var (layers, serviceComplete) = await LoadCompleteServiceLayersAsync(service);
            complete &= serviceComplete;
            ids.UnionWith(layers.Where(layer => layer.LayerId != currentLayerId).Select(layer => layer.LayerId));
        }

        return (ids.ToArray(), complete);
    }

    private async Task<(IReadOnlyList<OperateServiceLayer> Layers, bool Complete)> LoadCompleteServiceLayersAsync(
        OperateServiceDetail service)
    {
        if (service.ReportedLayerCount is not { } total || total <= service.Layers.Count)
        {
            return (service.Layers, true);
        }

        if (operateData is null)
        {
            return (service.Layers, false);
        }

        var full = await operateData.FindServiceAsync(service.Name);
        var layers = full?.Layers ?? service.Layers;
        return (layers, layers.Count >= total);
    }
}
