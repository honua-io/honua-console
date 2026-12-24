using System.Text.Json.Nodes;

namespace Honua.Console.Shell.Tests;

// The stored drawings leave out what the builder could fill in: the default symbol, minimum values, outlines and opacity.
internal static class StoredDrawings
{
    public const string ClassBreaks = """
        { "type": "classBreaks", "field": "assessed_value", "futureSetting": 1,
          "classBreakInfos": [
            { "classMaxValue": 100.125, "futureSetting": 2, "symbol": { "type": "esriSFS", "style": "esriSFSSolid", "color": [10, 20, 30, 201], "futureSetting": 3 } },
            { "classMaxValue": 200, "label": "High", "futureSetting": 4,
              "symbol": { "type": "esriSFS", "style": "esriSFSSolid", "color": [1, 2, 3],
                "outline": { "type": "esriSLS", "style": "esriSLSDot", "color": [40, 50, 60, 128], "width": 1.257 } } } ] }
        """;

    public static JsonObject Drawing(string renderer) => new()
    {
        ["renderer"] = JsonNode.Parse(renderer),
        ["futureSetting"] = new JsonObject { ["nested"] = "kept" },
        ["labelingInfo"] = JsonNode.Parse("""
            [ { "labelExpressionInfo": { "expression": "$feature.name", "futureSetting": 1 }, "futureSetting": 2,
                "symbol": { "type": "esriTS", "color": [15, 23, 42, 200], "haloColor": [255, 255, 255, 90], "futureSetting": 3,
                  "font": { "family": "Serif", "size": 9, "futureSetting": 4 } } } ]
            """)
    };

    public static JsonObject With(JsonObject stored, Action<JsonObject> change)
    {
        var expected = stored.DeepClone().AsObject();
        change(expected);
        return expected;
    }
}
