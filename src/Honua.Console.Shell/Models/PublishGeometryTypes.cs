namespace Honua.Console.Shell.Models;

public static class PublishGeometryTypes
{
    public const string ChoiceRequired = "Select the geometry type used by this dataset.";

    public static IReadOnlyList<(string Value, string Label)> Choices { get; } =
    [
        ("Point", "Point"),
        ("MultiPoint", "Multi-point"),
        ("LineString", "Line"),
        ("MultiLineString", "Multi-line"),
        ("Polygon", "Polygon"),
        ("MultiPolygon", "Multi-polygon")
    ];

    public static bool NeedsChoice(ServiceLayerPublishTable table) =>
        !string.IsNullOrWhiteSpace(table.GeometryColumn) && !IsConcrete(table.GeometryType);

    public static bool LacksChoice(ServiceLayerPublishTable table, string? choice) =>
        NeedsChoice(table) && string.IsNullOrWhiteSpace(choice);

    public static string? Resolve(ServiceLayerPublishTable table, string? choice) =>
        NeedsChoice(table) ? choice : table.GeometryType;

    // The server also reports a generic column with its dimension: GeometryZ, GeometryM or GeometryZM.
    private static bool IsConcrete(string? geometryType)
    {
        var name = (geometryType ?? string.Empty).Replace("_", string.Empty).Replace(" ", string.Empty).ToUpperInvariant();
        return name is not ("" or "GEOMETRY" or "GEOMETRYZ" or "GEOMETRYM" or "GEOMETRYZM");
    }
}
