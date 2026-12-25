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
        var services = await ServiceByNameReader.ReadAsync(source, selection.ServiceName, cancellationToken);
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

    private static OperateSectionResult<IReadOnlyList<ConsolePublicationNode>> Denied(OperateSectionStatus status, string message) =>
        OperateSectionResult<IReadOnlyList<ConsolePublicationNode>>.Denied(status, message);
}
