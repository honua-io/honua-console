using System.Net;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

// The server-wide id of a layer, or the reason why it is not known.
public sealed record ServiceLayer(int? StorageLayerId, string Problem = "");

// Finds the layer that a form targets: a service by its id or its name, and the layer's position in that service.
public sealed class ServiceLayerLookup(IConsolePublicationNavigationSource navigation, IHonuaConsoleContentClient content)
{
    public async Task<ServiceLayer> ReadAsync(HonuaAdminServiceLayer target, CancellationToken cancellationToken = default)
    {
        var (serviceName, problem) = await FindServiceNameAsync(target.ServiceName, cancellationToken);
        if (serviceName is null)
        {
            return Unknown(problem);
        }

        var connections = await navigation.ReadConnectionsAsync(cancellationToken);
        if (!connections.IsAllowed || connections.Value is null)
        {
            return LayerNotLookedUp(connections.Message);
        }

        var layers = await navigation.ReadLayersAsync(serviceName, connections.Value, cancellationToken);
        return layers.IsAllowed && layers.Value is not null
            ? Find(layers, target with { ServiceName = serviceName })
            : LayerNotLookedUp(layers.Message);
    }

    // The server takes an exact id first and then a name in any letter case. Layers are listed only by the exact name.
    private async Task<(string? Name, string Problem)> FindServiceNameAsync(string idOrName, CancellationToken cancellationToken)
    {
        var item = await content.GetAsync(idOrName, cancellationToken);
        if (item.Data is { ItemType: HonuaConsoleContentItemTypes.Service } byId)
        {
            return (byId.Name, string.Empty);
        }

        if (item.Issue is { StatusCode: not (int)HttpStatusCode.NotFound } issue)
        {
            return (null, ServiceNotLookedUp(issue.Detail));
        }

        var services = await ServiceByNameReader.ReadAsync(navigation, idOrName, cancellationToken);
        if (!services.IsAllowed || services.Value is null)
        {
            return (null, ServiceNotLookedUp(services.Message));
        }

        return services.Value is [var byName, ..]
            ? (byName.ServiceName, string.Empty)
            : (null, $"No service with the id or name {idOrName} was found.");
    }

    private static ServiceLayer Find(
        OperateSectionResult<IReadOnlyList<ConsolePublicationLayer>> layers, HonuaAdminServiceLayer target)
    {
        var ids = layers.Value!
            .Where(layer => layer.ServiceLayerIndex == target.Index && layer.StorageLayerId is not null)
            .Select(layer => layer.StorageLayerId)
            .Distinct()
            .ToArray();
        return ids switch
        {
            [{ } id] => new(id),
            [] when layers.PartialResult => Unknown($"Layer {target.Index} was not found in service {target.ServiceName}, and some connections could not be read."),
            [] => Unknown($"Layer {target.Index} was not found in service {target.ServiceName}."),
            _ => Unknown($"More than one layer {target.Index} was found in service {target.ServiceName}.")
        };
    }

    private static string ServiceNotLookedUp(string reason) => $"The target service could not be looked up. {reason}";

    private static ServiceLayer LayerNotLookedUp(string reason) => Unknown($"The target layer could not be looked up. {reason}");

    private static ServiceLayer Unknown(string problem) => new(null, problem);
}
