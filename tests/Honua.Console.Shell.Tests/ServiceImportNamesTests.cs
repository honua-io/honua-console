using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Tests;

public sealed class ServiceImportNamesTests
{
    private static readonly ConsoleServiceImportService RoadFeatures = Service("Roads", "Roads/FeatureServer");
    private static readonly ConsoleServiceImportService RoadMap = Service("Roads", "Roads/MapServer");
    private static readonly ConsoleServiceImportService Parks = Service("Parks", "Parks/FeatureServer");

    [Fact]
    public void AServiceWithItsOwnNameKeepsThePlainNames()
    {
        var names = new ServiceImportNames([Parks, RoadFeatures, RoadMap]);

        Assert.Null(names.Suffix(Parks));
        Assert.Equal("imp_parks", names.Service(Parks));
        Assert.Equal("imp_parks_lines_3", names.Table(Parks, Parks.Layers[0]));
    }

    [Fact]
    public void ServicesWithTheSameNameGetDifferentServicesAndTables()
    {
        var names = new ServiceImportNames([RoadFeatures, RoadMap]);

        Assert.Equal($"imp_roads_{names.Suffix(RoadFeatures)}", names.Service(RoadFeatures));
        Assert.Equal($"imp_roads_lines_{names.Suffix(RoadFeatures)}_3", names.Table(RoadFeatures, RoadFeatures.Layers[0]));
        AssertDistinct(names, RoadFeatures, RoadMap);
    }

    [Fact]
    public void NamesDoNotDependOnTheOrderOfTheCatalog()
    {
        var names = new ServiceImportNames([RoadFeatures, Parks, RoadMap]);
        var reordered = new ServiceImportNames([RoadMap, RoadFeatures, Parks]);

        Assert.All([RoadFeatures, RoadMap, Parks], service =>
        {
            Assert.Equal(names.Service(service), reordered.Service(service));
            Assert.Equal(names.Table(service, service.Layers[0]), reordered.Table(service, service.Layers[0]));
        });
    }

    [Theory]
    [InlineData("道路", "公園")]
    [InlineData("Roads-2024", "Roads 2024")]
    [InlineData("A very long service name that goes past the limit of a table, north", "A very long service name that goes past the limit of a table, south")]
    public void NamesThatBecomeEqualInHonuaAreKeptApart(string first, string second)
    {
        var one = Service(first, "one/FeatureServer");
        var other = Service(second, "other/FeatureServer");

        AssertDistinct(new ServiceImportNames([one, other]), one, other);
    }

    [Fact]
    public void ASourceThatCannotBeImportedDoesNotChangeTheNames()
    {
        var tiles = Service("Roads", "Roads/ImageServer") with { ServiceType = "ImageServer" };

        Assert.Null(new ServiceImportNames([RoadFeatures, tiles]).Suffix(RoadFeatures));
    }

    private static void AssertDistinct(ServiceImportNames names, ConsoleServiceImportService one, ConsoleServiceImportService other)
    {
        Assert.NotEqual(names.Service(one), names.Service(other));
        var tables = new[] { names.Table(one, one.Layers[0]), names.Table(other, other.Layers[0]) };
        Assert.NotEqual(tables[0], tables[1]);
        Assert.All(tables.Append(names.Service(one)), name => Assert.InRange(name.Length, 1, 63));
    }

    private static ConsoleServiceImportService Service(string name, string path) => new()
    {
        ServiceName = name,
        ServiceType = path.Split('/')[^1],
        ServiceUrl = $"https://source.example/{path}",
        Layers = [new ConsoleServiceImportLayer { LayerId = 3, Name = "Lines" }],
    };
}
