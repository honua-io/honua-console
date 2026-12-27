using System.Globalization;

namespace Honua.Console.Shell.Models;

// Only the GeoServices REST server types and the classic OGC services are routed per service; the other
// HTTP protocols have one server root and expose the service as a collection or type name inside it.
// Terrain and elevation are addressed per dataset and gRPC per RPC method, so they have no service URL.
// Checked against the honua-server endpoint registry.
public static class HonuaServedRoutes
{
    public static string? PathFor(string? serviceName, string protocol, string? folderName = null)
    {
        var service = ServicePathSegment(serviceName, folderName);

        return protocol switch
        {
            "FeatureServer" when service is not null => $"/rest/services/{service}/FeatureServer",
            "MapServer" when service is not null => $"/rest/services/{service}/MapServer",
            "ImageServer" when service is not null => $"/rest/services/{service}/ImageServer",
            "GPServer" when service is not null => $"/rest/services/{service}/GPServer",
            "VectorTileServer" when service is not null => $"/rest/services/{service}/VectorTileServer",
            "Wms" when service is not null => $"/rest/services/{service}/MapServer/WMS",
            "Wmts" when service is not null => $"/rest/services/{service}/MapServer/WMTS",
            "Wcs" when service is not null => $"/rest/services/{service}/ImageServer/WCS",
            "Wfs20" => "/wfs",
            "OgcFeatures" => "/ogc/features",
            OgcTilesProtocol => "/ogc/tiles",
            "OGC-API-Maps" => "/ogc/maps",
            "OGC-API-Coverages" => "/ogc/coverages",
            "OData" => "/odata",
            "Stac" => "/stac",
            "SensorThings" => "/sta/v1.1",
            _ => null,
        };
    }

    // honua-server serves WMS at /ogc/services/{serviceId}/wms (and /MapServer/WMS), never /ImageServer/WMS.
    public static string? PathForImageService(string? serviceName, string protocol, string? folderName = null) =>
        string.Equals(protocol, "Wms", StringComparison.Ordinal) && ServicePathSegment(serviceName, folderName) is { } service
            ? $"/ogc/services/{service}/wms"
            : PathFor(serviceName, protocol, folderName);

    private static string? ServicePathSegment(string? serviceName, string? folderName) =>
        serviceName is null ? null : (string.IsNullOrEmpty(folderName) ? "" : Uri.EscapeDataString(folderName) + "/") + Uri.EscapeDataString(serviceName);

    public const string OgcTilesProtocol = "OGC-API-Tiles";

    // OGC collections advertise a published layer under its storage layer id; the template keeps the
    // literal {z}/{y}/{x} placeholders that desktop tile clients substitute.
    public static string OgcTileTemplateFor(string tilesRootUrl, int storageLayerId, string format) =>
        string.Create(CultureInfo.InvariantCulture,
            $"{tilesRootUrl.TrimEnd('/')}/collections/{storageLayerId}/tiles/WebMercatorQuad/{{z}}/{{y}}/{{x}}?f={format}");

    public static string BrowserHrefFor(string? protocol, string url)
    {
        if (string.IsNullOrWhiteSpace(url) || !IsGeoServicesProtocol(protocol))
        {
            return url;
        }

        var hashIndex = url.IndexOf('#');
        var withoutFragment = hashIndex >= 0 ? url[..hashIndex] : url;
        var fragment = hashIndex >= 0 ? url[hashIndex..] : string.Empty;

        var queryIndex = withoutFragment.IndexOf('?');
        if (queryIndex >= 0)
        {
            var query = withoutFragment[(queryIndex + 1)..];
            if (query.Split('&', StringSplitOptions.RemoveEmptyEntries)
                .Any(pair => pair.StartsWith("f=", StringComparison.OrdinalIgnoreCase)))
            {
                return url;
            }

            var separator = query.Length == 0 ? string.Empty : "&";
            return $"{withoutFragment}{separator}f=pjson{fragment}";
        }

        return $"{withoutFragment}?f=pjson{fragment}";
    }

    public static bool IsSafeExternalUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && (string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
            || string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase));

    private static bool IsGeoServicesProtocol(string? protocol) =>
        protocol?.Trim().ToLowerInvariant() is
            "featureserver" or "mapserver" or "imageserver" or "gpserver" or "vectortileserver";
}
