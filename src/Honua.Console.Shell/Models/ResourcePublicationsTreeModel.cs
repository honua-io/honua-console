namespace Honua.Console.Shell.Models;

public sealed record ResourceTreeNode(
    string ResourceId,
    string Name,
    string Source,
    string Status,
    long FeatureCount,
    string? GeometryType,
    IReadOnlyList<PublicationTreeNode> Publications)
{
    public bool HasPublications => Publications.Count > 0;

    private const string SourceTableSeparator = " / ";

    public string StoredTableName => Source.LastIndexOf(SourceTableSeparator, StringComparison.Ordinal) is var at and >= 0
        ? Source[(at + SourceTableSeparator.Length)..]
        : Name;
}

public sealed record PublicationTreeNode(
    string ProtocolId,
    string ProtocolLabel,
    bool IsLive,
    string? Route)
{
    public string? ServiceName { get; init; }
}

public static class ResourcePublicationsTreeBuilder
{
    public static IReadOnlyList<ResourceTreeNode> Build(
        IReadOnlyList<OperateResourceEditPreview> resources,
        IReadOnlyList<OperateServiceDetail> services)
    {
        ArgumentNullException.ThrowIfNull(resources);
        ArgumentNullException.ThrowIfNull(services);

        // Map each canonical resource id → the (serviceType, serviceName) pairs that publish it.
        var publicationsByResource = new Dictionary<string, List<(string ServiceType, string? ServiceName, string? FolderName, string ServiceIdentity)>>(StringComparer.Ordinal);
        foreach (var service in services)
        {
            foreach (var layer in service.Layers)
            {
                if (string.IsNullOrWhiteSpace(layer.CanonicalResourceId))
                {
                    continue;
                }

                if (!publicationsByResource.TryGetValue(layer.CanonicalResourceId, out var list))
                {
                    list = [];
                    publicationsByResource[layer.CanonicalResourceId] = list;
                }

                list.Add((service.ServiceType, service.PublicServiceName, service.FolderName, service.Name));
            }
        }

        var nodes = new List<ResourceTreeNode>(resources.Count);
        foreach (var resource in resources)
        {
            publicationsByResource.TryGetValue(resource.ResourceId, out var publications);
            var publicationNodes = BuildPublicationNodes(publications);
            nodes.Add(new ResourceTreeNode(
                resource.ResourceId,
                resource.Name,
                resource.Source,
                Status: publicationNodes.Count > 0 ? "Running" : "Draft",
                FeatureCount: 0,
                GeometryType: null,
                Publications: publicationNodes));
        }

        return nodes;
    }

    private static IReadOnlyList<PublicationTreeNode> BuildPublicationNodes(
        List<(string ServiceType, string? ServiceName, string? FolderName, string ServiceIdentity)>? publications)
    {
        if (publications is null || publications.Count == 0)
        {
            return [];
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var nodes = new List<PublicationTreeNode>();
        foreach (var (serviceType, serviceName, folderName, serviceIdentity) in publications)
        {
            // A service's ServiceType can arrive as a metadata-v2 string (esri-feature-service), a joined
            // list of protocol names (FeatureServer, MapServer), or a display name (Feature service) depending
            // on the source — resolve it to its protocol descriptors so existing published resources show as
            // Running with previewable publications instead of falling through to Draft.
            var resolved = PublishProtocolCatalog.ResolveServiceTypeProtocols(serviceType);
            var isImageService = ConsoleServiceKind.IsImageOnlyService(resolved.Select(d => d.Id));
            foreach (var descriptor in resolved)
            {
                if (!seen.Add(descriptor.Id))
                {
                    continue;
                }

                var routeService = serviceName is null ? null : PublishProtocolCatalog.ServiceNameFor(serviceName);
                var route = isImageService
                    ? HonuaServedRoutes.PathForImageService(routeService, descriptor.Id, folderName)
                    : HonuaServedRoutes.PathFor(routeService, descriptor.Id, folderName);
                nodes.Add(new PublicationTreeNode(
                    descriptor.Id,
                    descriptor.Label,
                    IsLive: true,
                    Route: route)
                { ServiceName = serviceIdentity });
            }
        }

        // Stable protocol order (catalog order) for display.
        return nodes
            .OrderBy(node => PublishProtocolCatalog.All.ToList().FindIndex(d => d.Id == node.ProtocolId))
            .ToArray();
    }
}
