namespace Honua.Console.Shell.Models;

public enum ConsoleServiceCategory
{
    Data,
    Geoprocessing,
    Geocoding,
    Geometry
}

public static class ConsoleServiceKind
{
    private static readonly HashSet<string> LayerProtocols = new(StringComparer.OrdinalIgnoreCase)
    {
        "FeatureServer",
        "MapServer",
        "ImageServer",
        "OgcFeatures",
        "OGC-API-Features",
        "Wms",
        "Wfs",
        "Wfs20",
        "Wmts",
        "OData",
        "OGC-API-Tiles",
        "Stac",
        "VectorTiles",
        "SceneServer",
        "SensorThings"
    };

    private static readonly HashSet<string> GeoprocessingProtocols = new(StringComparer.OrdinalIgnoreCase)
    {
        "GPServer",
        "OgcProcesses",
        "OGC-API-Processes",
        "Processes"
    };

    private static readonly HashSet<string> RasterOnlyProtocols = new(StringComparer.OrdinalIgnoreCase)
    {
        "ImageServer",
        "Wcs",
        "OGC-API-Coverages",
        "Coverages"
    };

    private static readonly HashSet<string> ImageServiceProtocols = new(StringComparer.OrdinalIgnoreCase)
    {
        "ImageServer",
        "Wms",
        "Wmts",
        "Wcs",
        "OGC-API-Coverages",
        "Coverages",
        "OGC-API-Maps",
        "OGC-API-Tiles",
        "Stac",
        "Terrain",
        "Elevation"
    };

    private static readonly HashSet<string> VectorServiceProtocols = new(StringComparer.OrdinalIgnoreCase)
    {
        "FeatureServer",
        "MapServer",
        "VectorTileServer"
    };

    public static bool IsImageOnlyService(IEnumerable<string>? protocols)
    {
        var items = Normalize(protocols);
        return items.Any(p => string.Equals(p, "ImageServer", StringComparison.OrdinalIgnoreCase))
            && !items.Any(VectorServiceProtocols.Contains);
    }

    public static bool IsImageOnlyService(OperateServiceDetail? service)
    {
        if (service is null) return false;
        if (IsImageOnlyService(service.Protocols)) return true;
        return service.Layers.Count > 0
            && service.Layers.All(layer => layer.Geometry.Contains("raster", StringComparison.OrdinalIgnoreCase));
    }

    public static IReadOnlyList<string> FilterProtocolsForService(
        OperateServiceDetail? service,
        IReadOnlyList<string> available,
        IReadOnlyCollection<string> enabled)
    {
        var enabledSet = new HashSet<string>(enabled, StringComparer.OrdinalIgnoreCase);
        var category = Classify(service is not null && Normalize(service.Protocols).Length > 0
            ? service.Protocols
            : enabled);

        if (category == ConsoleServiceCategory.Geoprocessing)
        {
            return available
                .Where(protocol => GeoprocessingProtocols.Contains(protocol) || enabledSet.Contains(protocol))
                .ToArray();
        }

        if (category == ConsoleServiceCategory.Geocoding)
        {
            return available
                .Where(protocol => GeocodingProtocols.Contains(protocol) || enabledSet.Contains(protocol))
                .ToArray();
        }

        if (category == ConsoleServiceCategory.Geometry)
        {
            return available
                .Where(protocol => GeometryProtocols.Contains(protocol) || enabledSet.Contains(protocol))
                .ToArray();
        }

        if (IsImageOnlyService(service))
        {
            return available
                .Where(protocol => ImageServiceProtocols.Contains(protocol) || enabledSet.Contains(protocol))
                .ToArray();
        }

        return available
            .Where(protocol =>
                (!GeoprocessingProtocols.Contains(protocol)
                    && !GeocodingProtocols.Contains(protocol)
                    && !GeometryProtocols.Contains(protocol))
                || enabledSet.Contains(protocol))
            .ToArray();
    }

    public static bool ServesLayer(string protocol, OperateServiceLayer layer) =>
        !GeoprocessingProtocols.Contains(protocol)
        && (!RasterOnlyProtocols.Contains(protocol) || layer.Geometry.Contains("raster", StringComparison.OrdinalIgnoreCase));

    private static readonly HashSet<string> GeocodingProtocols = new(StringComparer.OrdinalIgnoreCase)
    {
        "GeocodeServer"
    };

    private static readonly HashSet<string> GeometryProtocols = new(StringComparer.OrdinalIgnoreCase)
    {
        "GeometryServer"
    };

    public static ConsoleServiceCategory Classify(IEnumerable<string>? protocols)
    {
        var items = Normalize(protocols);
        if (items.Length == 0 || items.Any(LayerProtocols.Contains))
        {
            return ConsoleServiceCategory.Data;
        }

        if (items.Any(GeoprocessingProtocols.Contains))
        {
            return ConsoleServiceCategory.Geoprocessing;
        }

        if (items.Any(GeocodingProtocols.Contains))
        {
            return ConsoleServiceCategory.Geocoding;
        }

        return items.Any(GeometryProtocols.Contains)
            ? ConsoleServiceCategory.Geometry
            : ConsoleServiceCategory.Data;
    }

    public static bool IsLayerService(IEnumerable<string>? protocols) =>
        Classify(protocols) == ConsoleServiceCategory.Data;

    public static string TabLabel(ConsoleServiceCategory category) => category switch
    {
        ConsoleServiceCategory.Geoprocessing => "Processes / Tasks",
        ConsoleServiceCategory.Geocoding => "Locators",
        ConsoleServiceCategory.Geometry => "Operations",
        _ => "Layers"
    };

    public static string SummaryLabel(ConsoleServiceCategory category) => category switch
    {
        ConsoleServiceCategory.Geoprocessing => "Geoprocessing service",
        ConsoleServiceCategory.Geocoding => "Geocoding service",
        ConsoleServiceCategory.Geometry => "Geometry service",
        _ => "Data service"
    };

    public static string InventoryLabel(ConsoleServiceCategory category) => TabLabel(category);

    public static string TreeIconName(ConsoleServiceCategory category) => category switch
    {
        ConsoleServiceCategory.Geoprocessing => "process",
        _ => "service"
    };

    private static string[] Normalize(IEnumerable<string>? protocols) =>
        protocols is null
            ? []
            : protocols
                .SelectMany(value => value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                .ToArray();
}
