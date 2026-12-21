using Honua.Console.Contracts;
using Honua.Sdk.Admin.Models;
using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

public sealed class ConsolePublicationPathReader(
    IConsolePublicationNavigationSource source, string environmentLabel = "Services", IReadOnlyList<Folder>? catalogFolders = null)
{
    public async Task<OperateSectionResult<IReadOnlyList<ConsolePublicationNode>>> ReadAsync(
        ConsolePublicationLayerSelection selection, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(selection.ServiceName)) return Empty();
        var services = await ReadServicesAsync(selection.ServiceName, cancellationToken);
        if (!services.IsAllowed || services.Value is null) return Denied(services.Status, services.Message);
        if (services.Value.Count != 1) return Empty();

        var tree = new ConsolePublicationTree();
        tree.Load(new HonuaAdminServicePage { Items = services.Value.ToArray(), Total = 1 }, environmentLabel, catalogFolders);
        var service = ConsolePublicationTree.Descendants(tree.Root).Single(node => node.Kind == ConsolePublicationNodeKind.Service);
        service.Children = ConsolePublicationTree.LayerNodes(service,
            [ConsolePublicationLayer.Project(selection.ResourceId, selection.LayerName, selection.GeometryType)]);
        return OperateSectionResult<IReadOnlyList<ConsolePublicationNode>>.Allowed(tree.PathTo($"/operate/layers/{Uri.EscapeDataString(selection.ResourceId)}"));
    }

    private static OperateSectionResult<IReadOnlyList<ConsolePublicationNode>> Empty() =>
        OperateSectionResult<IReadOnlyList<ConsolePublicationNode>>.Allowed([]);

    private async Task<OperateSectionResult<IReadOnlyList<ServiceSummary>>> ReadServicesAsync(string serviceName, CancellationToken token)
    {
        var services = new List<ServiceSummary>();
        var query = HonuaAdminCatalogQuery.First with { NameQuery = serviceName };
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var read = await source.ReadServicesAsync(query, token);
            if (!read.IsAllowed)
                return OperateSectionResult<IReadOnlyList<ServiceSummary>>.Denied(read.Status, read.Message);
            if (read.PartialResult || read.Value is null)
                return OperateSectionResult<IReadOnlyList<ServiceSummary>>.Denied(
                    OperateSectionStatus.Unavailable, "The service catalog read was incomplete.");
            var page = read.Value;
            if (!HonuaAdminCatalogReader.IsValidPage(page, query) || (long)services.Count + page.Items.Length > page.Total)
                return OperateSectionResult<IReadOnlyList<ServiceSummary>>.Denied(
                    OperateSectionStatus.Unavailable, "The service catalog did not return a valid page.");
            services.AddRange(page.Items);
            if (services.Count >= page.Total)
                return OperateSectionResult<IReadOnlyList<ServiceSummary>>.Allowed(services
                    .Where(service => string.Equals(service.ServiceName, serviceName, StringComparison.OrdinalIgnoreCase)).ToArray());
            query = query.Next();
        }
    }

    private static OperateSectionResult<IReadOnlyList<ConsolePublicationNode>> Denied(OperateSectionStatus status, string message) =>
        OperateSectionResult<IReadOnlyList<ConsolePublicationNode>>.Denied(status, message);
}
