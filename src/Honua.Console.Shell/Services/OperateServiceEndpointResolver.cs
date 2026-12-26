using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

internal sealed class OperateServiceEndpointResolver(Uri serverBaseUri)
{
    private string BaseUri => serverBaseUri.ToString().TrimEnd('/');

    public IReadOnlyList<OperateServiceEndpoint> ForService(string? serviceName, IReadOnlyList<string> protocols, string? folderName = null)
    {
        var routeFor = ConsoleServiceKind.IsImageOnlyService(protocols)
            ? (Func<string?, string, string?, string?>)HonuaServedRoutes.PathForImageService
            : HonuaServedRoutes.PathFor;
        return protocols.Select(protocol => new OperateServiceEndpoint(
            protocol,
            routeFor(serviceName, protocol, folderName) is { } path ? BaseUri + path : null,
            ProtocolStatus(protocol))).ToArray();
    }

    internal string? ProtocolUrl(string? serviceName, string protocol, string? folderName = null) =>
        HonuaServedRoutes.PathFor(serviceName, protocol, folderName) is { } path
            ? BaseUri + path : null;

    private string ProtocolStatus(string protocol) => protocol switch
    {
        "Grpc" => $"{BaseUri} · gRPC / gRPC-Web · geospatial.v1.FeatureService",
        "Terrain" => $"{BaseUri}/terrain/{{datasetId}}/tile.json · per-dataset tile manifest",
        "Elevation" => $"{BaseUri}/elevation/{{datasetId}}/value · per-dataset elevation query",
        _ => "Exposed by honua-server",
    };
}
