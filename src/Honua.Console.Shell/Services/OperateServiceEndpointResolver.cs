using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

internal sealed class OperateServiceEndpointResolver(Uri serverBaseUri)
{
    public IReadOnlyList<OperateServiceEndpoint> ForService(string? serviceName, IReadOnlyList<string> protocols, string? folderName = null) =>
        protocols.Select(protocol => new OperateServiceEndpoint(
            protocol, ProtocolUrl(serviceName, protocol, folderName), ProtocolStatus(protocol))).ToArray();

    internal string? ProtocolUrl(string? serviceName, string protocol, string? folderName = null) =>
        HonuaServedRoutes.PathFor(serviceName, protocol, folderName) is { } path
            ? serverBaseUri.ToString().TrimEnd('/') + path : null;

    private static string ProtocolStatus(string protocol) => protocol switch
    {
        "Grpc" => "gRPC (HTTP/2)",
        "Terrain" => "Per-dataset route (/terrain/{datasetId}/tile.json)",
        "Elevation" => "Per-dataset route (/elevation/{datasetId}/value)",
        _ => "Exposed by honua-server",
    };
}
