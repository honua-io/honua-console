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
            AppendPublicationNodes(nodes, seen, (serviceType, serviceName, folderName, serviceIdentity));
        }

        // Stable protocol order (catalog order) for display.
        return nodes
            .OrderBy(node => PublishProtocolCatalog.All.ToList().FindIndex(d => d.Id == node.ProtocolId))
            .ToArray();
    }

    private static void AppendPublicationNodes(
        List<PublicationTreeNode> nodes,
        HashSet<string> seen,
        (string ServiceType, string? ServiceName, string? FolderName, string ServiceIdentity) publication)
    {
        // ServiceType may be a metadata-v2 string, joined protocol names, or a display name.
        var resolved = PublishProtocolCatalog.ResolveServiceTypeProtocols(publication.ServiceType);
        var routeFor = ConsoleServiceKind.IsImageOnlyService(resolved.Select(d => d.Id))
            ? (Func<string?, string, string?, string?>)HonuaServedRoutes.PathForImageService
            : HonuaServedRoutes.PathFor;
        var routeService = publication.ServiceName is null ? null : PublishProtocolCatalog.ServiceNameFor(publication.ServiceName);
        foreach (var descriptor in resolved)
        {
            if (!seen.Add(descriptor.Id)) continue;
            var route = routeFor(routeService, descriptor.Id, publication.FolderName);
            nodes.Add(new PublicationTreeNode(descriptor.Id, descriptor.Label, IsLive: true, Route: route)
            { ServiceName = publication.ServiceIdentity });
        }
    }
}
