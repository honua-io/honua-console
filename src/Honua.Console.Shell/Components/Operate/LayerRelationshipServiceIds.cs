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

        var results = await BoundedFanOut.RunAsync(
            siblingIds,
            (siblingId, token) => relationships.GetRelationshipsAsync(siblingId, token));
        if (results.Any(sibling => !sibling.Bound)) return null;

        foreach (var sibling in results)
        {
            usedIds.UnionWith(
                sibling.Relationships.Where(r => r.EsriRelationshipId.HasValue).Select(r => r.EsriRelationshipId!.Value));
        }

        return usedIds;
    }

    private async Task<int[]?> ResolveSiblingLayerIdsAsync(
        IReadOnlyList<OperateServiceDetail> services,
        int currentLayerId)
    {
        var layerLists = await BoundedFanOut.RunAsync(
            services,
            (service, token) => LoadCompleteServiceLayersAsync(service, token));
        if (layerLists.Any(layers => layers is null)) return null;

        return layerLists
            .SelectMany(layers => layers!)
            .Where(layer => layer.LayerId != currentLayerId)
            .Select(layer => layer.LayerId)
            .Distinct()
            .ToArray();
    }

    private async Task<IReadOnlyList<OperateServiceLayer>?> LoadCompleteServiceLayersAsync(
        OperateServiceDetail service,
        CancellationToken cancellationToken)
    {
        if (service.ReportedLayerCount is not { } total || total <= service.Layers.Count)
        {
            return service.Layers;
        }

        if (operateData is null) return null;

        var full = await operateData.FindServiceAsync(service.Name, cancellationToken);
        return full is not null && full.Layers.Count >= total ? full.Layers : null;
    }
}
