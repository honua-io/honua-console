using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.Shell.Tests;

public sealed class ServingProtocolRouteTests
{
    [Theory]
    [InlineData("FeatureServer", "/rest/services/Public%20Folder/Parcels/FeatureServer")]
    [InlineData("MapServer", "/rest/services/Public%20Folder/Parcels/MapServer")]
    [InlineData("ImageServer", "/rest/services/Public%20Folder/Parcels/ImageServer")]
    [InlineData("GPServer", "/rest/services/Public%20Folder/Parcels/GPServer")]
    [InlineData("Wms", "/rest/services/Public%20Folder/Parcels/MapServer/WMS")]
    [InlineData("Wmts", "/rest/services/Public%20Folder/Parcels/MapServer/WMTS")]
    [InlineData("Wcs", "/rest/services/Public%20Folder/Parcels/ImageServer/WCS")]
    [InlineData("Wfs20", "/wfs")]
    [InlineData("OgcFeatures", "/ogc/features")]
    [InlineData("OGC-API-Tiles", "/ogc/tiles")]
    [InlineData("OGC-API-Maps", "/ogc/maps")]
    [InlineData("OGC-API-Coverages", "/ogc/coverages")]
    [InlineData("OData", "/odata")]
    [InlineData("Stac", "/stac")]
    public void ProtocolUrl_FolderPublication_UsesTheRegisteredPublicEndpoint(string protocol, string path)
    {
        var projection = new OperateServiceEndpointResolver(new Uri("https://server.example/arcgis/"));

        Assert.Equal(path, HonuaServedRoutes.PathFor("Parcels", protocol, "Public Folder"));
        Assert.Equal("https://server.example/arcgis" + path, projection.ProtocolUrl("Parcels", protocol, "Public Folder"));
    }

    [Fact]
    public void ForService_ImageOnlyService_RoutesWmsToOgcServiceEndpoint()
    {
        var projection = new OperateServiceEndpointResolver(new Uri("https://server.example"));

        var endpoints = projection.ForService("oahu_imagery", ["ImageServer", "Wms", "Wcs"]);

        Assert.Equal("https://server.example/rest/services/oahu_imagery/ImageServer", endpoints[0].Url);
        Assert.Equal("https://server.example/ogc/services/oahu_imagery/wms", endpoints[1].Url);
        Assert.Equal("https://server.example/rest/services/oahu_imagery/ImageServer/WCS", endpoints[2].Url);
    }

    [Fact]
    public void FilterProtocolsForService_ImageServer_HidesVectorOnlyButKeepsAlreadyEnabled()
    {
        var imageService = new OperateServiceDetail(
            "oahu_imagery", "Oahu Imagery", "ImageServer, Wms", "Configured", "", [], [], []);
        string[] available =
        [
            "FeatureServer", "MapServer", "ImageServer", "VectorTileServer",
            "OgcFeatures", "Wfs20", "Wms", "Wcs", "OGC-API-Coverages",
            "OData", "Grpc", "SensorThings", "Terrain", "Elevation"
        ];

        var filtered = ConsoleServiceKind.FilterProtocolsForService(imageService, available, ["ImageServer", "Wms", "OData"]);

        Assert.Equal(["ImageServer", "Wms", "Wcs", "OGC-API-Coverages", "OData", "Terrain", "Elevation"], filtered);
    }

    [Fact]
    public void FilterProtocolsForService_VectorService_ReturnsAllAvailableProtocols()
    {
        var vectorService = new OperateServiceDetail(
            "parcels", "Parcels", "FeatureServer, MapServer", "Configured", "", [], [], []);
        string[] available = ["FeatureServer", "MapServer", "OgcFeatures", "Wfs20", "OData"];

        Assert.Equal(available, ConsoleServiceKind.FilterProtocolsForService(vectorService, available, ["FeatureServer"]));
    }

    [Fact]
    public void FilterProtocolsForService_GpService_AllowsOnlyGpProtocolsAndEnabled()
    {
        var gpService = new OperateServiceDetail(
            "buffer", "Buffer", "GPServer", "Configured", "", [], [], []);
        string[] available =
        [
            "FeatureServer", "MapServer", "GPServer", "OGC-API-Processes", "GeocodeServer", "GeometryServer"
        ];

        Assert.Equal(
            ["GPServer", "OGC-API-Processes"],
            ConsoleServiceKind.FilterProtocolsForService(gpService, available, ["GPServer"]));
    }

    [Theory]
    [InlineData("GeocodeServer", "GeocodeServer")]
    [InlineData("GeometryServer", "GeometryServer")]
    public void FilterProtocolsForService_GeocodingAndGeometryServices_FilterToMatchingProtocol(
        string kindProtocol,
        string expected)
    {
        var service = new OperateServiceDetail(
            "svc", "Service", kindProtocol, "Configured", "", [], [], []);
        string[] available = ["FeatureServer", "GPServer", "GeocodeServer", "GeometryServer"];

        Assert.Equal([expected], ConsoleServiceKind.FilterProtocolsForService(service, available, [kindProtocol]));
    }

    [Fact]
    public void FilterProtocolsForService_DataService_HidesGpGeocodingAndGeometryProtocols()
    {
        var dataService = new OperateServiceDetail(
            "parcels", "Parcels", "FeatureServer", "Configured", "", [], [], []);
        string[] available = ["FeatureServer", "MapServer", "GPServer", "OGC-API-Processes", "GeocodeServer", "GeometryServer"];

        Assert.Equal(
            ["FeatureServer", "MapServer"],
            ConsoleServiceKind.FilterProtocolsForService(dataService, available, ["FeatureServer"]));
    }

    [Theory]
    [InlineData("https://server.example/rest/services/roads/FeatureServer")]
    [InlineData("http://localhost:5000/ogc/features")]
    public void IsSafeExternalUrl_AllowsAbsoluteHttpAndHttps(string url)
    {
        Assert.True(HonuaServedRoutes.IsSafeExternalUrl(url));
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("/relative/path")]
    [InlineData("")]
    [InlineData(null)]
    public void IsSafeExternalUrl_RejectsNonHttpOrRelativeUrls(string? url)
    {
        Assert.False(HonuaServedRoutes.IsSafeExternalUrl(url));
    }
}
