using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

internal sealed class OperateServiceEndpointResolver(Uri serverBaseUri)
{
    private string BaseUri => serverBaseUri.ToString().TrimEnd('/');

    public IReadOnlyList<OperateServiceEndpoint> ForService(string? serviceName, IReadOnlyList<string> protocols, string? folderName = null)
    {
        var isImageService = ConsoleServiceKind.IsImageOnlyService(protocols);
        return protocols.Select(protocol => new OperateServiceEndpoint(
            protocol, ProtocolUrlFor(serviceName, protocol, folderName, isImageService), ProtocolStatus(protocol))).ToArray();
    }

    internal string? ProtocolUrl(string? serviceName, string protocol, string? folderName = null) =>
        ProtocolUrlFor(serviceName, protocol, folderName, isImageService: false);

    private string? ProtocolUrlFor(string? serviceName, string protocol, string? folderName, bool isImageService)
    {
        var path = isImageService
            ? HonuaServedRoutes.PathForImageService(serviceName, protocol, folderName)
            : HonuaServedRoutes.PathFor(serviceName, protocol, folderName);
        return path is null ? null : BaseUri + path;
    }

    private string ProtocolStatus(string protocol) => protocol switch
    {
        "Grpc" => $"{BaseUri} · gRPC / gRPC-Web · geospatial.v1.FeatureService",
        "Terrain" => $"{BaseUri}/terrain/{{datasetId}}/tile.json · per-dataset tile manifest",
        "Elevation" => $"{BaseUri}/elevation/{{datasetId}}/value · per-dataset elevation query",
        _ => "Exposed by honua-server",
    };
}
