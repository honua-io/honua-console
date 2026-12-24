using System.Text.Json.Nodes;
using Bunit;
using static Honua.Console.Shell.Tests.LayerStyleEditorHost;

namespace Honua.Console.Shell.Tests;

// Every object of the stored drawings holds a "futureSetting", so a part that is rebuilt instead of kept fails here.
public sealed class LayerStyleRestoreTests
{
    private const string UniqueValueRenderer = """
        {
          "type": "uniqueValue", "field1": "zoning", "field2": "district", "field3": "phase", "fieldDelimiter": ",",
          "rotationType": "geographic", "rotationExpression": "[angle]", "futureSetting": 1,
          "visualVariables": [ { "type": "transparencyInfo", "field": "score", "futureSetting": 2 } ],
          "defaultLabel": "Unzoned",
          "defaultSymbol": { "type": "esriSFS", "style": "esriSFSCross", "color": [1, 2, 3, 40], "futureSetting": 3,
            "outline": { "type": "esriSLS", "style": "esriSLSDash", "color": [4, 5, 6, 70], "width": 0.4, "futureSetting": 4 } },
          "uniqueValueInfos": [
            { "value": "R-1,North,2", "label": "Homes", "description": "Low density", "futureSetting": 5,
              "symbol": { "type": "esriSFS", "style": "esriSFSSolid", "color": [10, 20, 30, 200], "futureSetting": 6,
                "outline": { "type": "esriSLS", "style": "esriSLSDot", "color": [40, 50, 60, 128], "width": 1.25, "futureSetting": 7 } } },
            { "value": "C-2,South,1", "label": "Shops", "description": "Retail", "futureSetting": 8,
              "symbol": { "type": "esriPFS", "url": "hatch.png", "imageData": "AAAA", "width": 12, "height": 9, "futureSetting": 9 } } ]
        }
        """;

    private const string ClassBreaksRenderer = """
        {
          "type": "classBreaks", "field": "assessed_value", "minValue": 5, "classificationMethod": "esriClassifyQuantile",
          "normalizationType": "esriNormalizeByField", "normalizationField": "area", "futureSetting": 1,
          "backgroundFillSymbol": { "type": "esriSFS", "style": "esriSFSSolid", "color": [9, 9, 9, 9], "futureSetting": 2 },
          "classBreakInfos": [
            { "classMinValue": 5, "classMaxValue": 100, "label": "Low", "description": "To 100", "futureSetting": 3,
              "symbol": { "type": "esriSFS", "style": "esriSFSSolid", "color": [10, 20, 30, 200], "futureSetting": 4,
                "outline": { "type": "esriSLS", "style": "esriSLSDot", "color": [40, 50, 60, 128], "width": 1.25, "futureSetting": 5 } } } ]
        }
        """;

    private const string SimpleRenderer = """
        {
          "type": "simple", "label": "Parcels", "description": "All parcels", "futureSetting": 1,
          "visualVariables": [ { "type": "colorInfo", "field": "score", "futureSetting": 2 } ],
          "symbol": { "type": "esriSFS", "style": "esriSFSCross", "color": [10, 20, 30, 200], "futureSetting": 3,
            "outline": { "type": "esriSLS", "style": "esriSLSDot", "color": [40, 50, 60, 128], "width": 1.25, "futureSetting": 4 } }
        }
        """;

    private const string HeatmapRenderer = """
        { "type": "heatmap", "blurRadius": 10, "colorStops": [ { "ratio": 0, "color": [1, 2, 3, 4], "futureSetting": 1 } ], "futureSetting": 2 }
        """;

    [Theory]
    [InlineData(HeatmapRenderer, "simple", "uniqueValue")]
    [InlineData(UniqueValueRenderer, "uniqueValue", "simple")]
    [InlineData(UniqueValueRenderer, "uniqueValue", "classBreaks")]
    [InlineData(ClassBreaksRenderer, "classBreaks", "simple")]
    [InlineData(ClassBreaksRenderer, "classBreaks", "uniqueValue")]
    [InlineData(SimpleRenderer, "simple", "uniqueValue")]
    public void ReturningToTheStoredRendererTypeSavesTheStoredDrawing(string renderer, string storedType, string otherType)
    {
        var stored = Drawing(renderer);
        using var editor = new LayerStyleEditorHost(stored);

        editor.SelectRenderer(otherType);
        Assert.NotEqual(storedType, editor.SelectedRenderer);
        editor.SelectRenderer(storedType);

        Assert.Equal(storedType, editor.SelectedRenderer);
        AssertSameJson(stored, editor.Save());
    }

    [Fact]
    public void ReturningToTheStoredRendererTypeAndEditingOneColourChangesOnlyThatColour()
    {
        var stored = Drawing(UniqueValueRenderer);
        using var editor = new LayerStyleEditorHost(stored);

        editor.SelectRenderer("simple");
        editor.SelectRenderer("uniqueValue");
        editor.Page.Find("[data-style-unique-row=\"0\"] input[type=color]").Change("#ff0000");

        var expected = stored.DeepClone();
        expected["renderer"]!["uniqueValueInfos"]![0]!["symbol"]!["color"] = new JsonArray(255, 0, 0, 200);
        AssertSameJson(expected, editor.Save());
    }

    [Fact]
    public void EachRendererTypeKeepsTheEditsMadeToIt()
    {
        using var editor = new LayerStyleEditorHost(Drawing(SimpleRenderer));
        editor.SelectRenderer("classBreaks");
        editor.Page.Find("[data-style-add-break]").Click();
        var edited = editor.Save();

        editor.SelectRenderer("simple");
        editor.SelectRenderer("classBreaks");

        Assert.Equal(2, edited["renderer"]!["classBreakInfos"]!.AsArray().Count);
        AssertSameJson(edited, editor.Save());
    }

    [Fact]
    public void TurningLabelsOffAndOnAgainSavesTheStoredDrawing()
    {
        var stored = Drawing(UniqueValueRenderer);
        using var editor = new LayerStyleEditorHost(stored);

        editor.TurnLabelsOff();
        Assert.False(editor.Save().ContainsKey("labelingInfo"));
        editor.TurnLabelsOn();

        AssertSameJson(stored, editor.Save());
    }

    [Fact]
    public void LabelsComeBackWhenTheRendererTypeChangedWhileTheyWereOff()
    {
        var stored = Drawing(UniqueValueRenderer);
        using var editor = new LayerStyleEditorHost(stored);

        editor.TurnLabelsOff();
        editor.SelectRenderer("simple");
        editor.TurnLabelsOn();
        editor.SelectRenderer("uniqueValue");

        AssertSameJson(stored, editor.Save());
    }

    [Fact]
    public void TurningTheHaloOffAndOnAgainSavesTheStoredDrawing()
    {
        var stored = Drawing(UniqueValueRenderer);
        using var editor = new LayerStyleEditorHost(stored);

        editor.Page.Find("[data-style-label-halo]").Change(false);
        Assert.False(editor.Save()["labelingInfo"]![0]!["symbol"]!.AsObject().ContainsKey("haloSize"));
        editor.Page.Find("[data-style-label-halo]").Change(true);

        AssertSameJson(stored, editor.Save());
    }

    [Fact]
    public void TheHaloComesBackWhenTheLabelsWereTurnedOffAndOnWithoutIt()
    {
        var stored = Drawing(UniqueValueRenderer);
        using var editor = new LayerStyleEditorHost(stored);

        editor.Page.Find("[data-style-label-halo]").Change(false);
        editor.TurnLabelsOff();
        editor.TurnLabelsOn();
        editor.Page.Find("[data-style-label-halo]").Change(true);

        AssertSameJson(stored, editor.Save());
    }

    [Theory]
    [InlineData(UniqueValueRenderer)]
    [InlineData(ClassBreaksRenderer)]
    public void DrawingOtherValuesAgainSavesTheirStoredSymbol(string renderer)
    {
        var stored = Drawing(renderer);
        stored["renderer"]!["defaultSymbol"] = JsonNode.Parse("""{ "type": "esriPMS", "url": "other.png", "imageData": "AAAA", "width": 12, "height": 9, "futureSetting": 1 }""");
        stored["renderer"]!["defaultLabel"] = "Unzoned";
        using var editor = new LayerStyleEditorHost(stored);

        editor.Page.Find("[data-style-remove-default-symbol]").Click();
        Assert.False(editor.Save()["renderer"]!.AsObject().ContainsKey("defaultSymbol"));
        editor.Page.Find("[data-style-add-default-symbol]").Click();

        AssertSameJson(stored, editor.Save());
    }

    [Fact]
    public void ClearingTheDrawingAlsoForgetsItsRenderers()
    {
        using var editor = new LayerStyleEditorHost(Drawing(UniqueValueRenderer));

        editor.Page.Find("[data-layer-style-drawing]").Change(string.Empty);
        editor.SelectRenderer("uniqueValue");

        Assert.False(editor.Save()["renderer"]!.AsObject().ContainsKey("field2"));
    }

    [Fact]
    public void TextThatNamesTheRendererTwiceCanBeCorrected()
    {
        var stored = Drawing(UniqueValueRenderer);
        using var editor = new LayerStyleEditorHost(stored);

        editor.Page.Find("[data-layer-style-drawing]").Change("""{"renderer":{"type":"simple"},"renderer":{"type":"simple"}}""");
        editor.Page.Find("[data-layer-style-drawing]").Change(stored.ToJsonString());

        AssertSameJson(stored, editor.Save());
    }

    private static JsonObject Drawing(string renderer) => new()
    {
        ["renderer"] = JsonNode.Parse(renderer),
        ["transparency"] = 35,
        ["scaleSymbols"] = true,
        ["futureSetting"] = new JsonObject { ["nested"] = "kept" },
        ["labelingInfo"] = JsonNode.Parse("""
            [
              { "labelExpressionInfo": { "expression": "Upper($feature.name) + ' ha'", "title": "Name", "futureSetting": 1 },
                "labelPlacement": "esriServerPolygonPlacementAlwaysHorizontal", "where": "area > 5", "minScale": 50000, "maxScale": 100, "futureSetting": 2,
                "symbol": { "type": "esriTS", "color": [15, 23, 42, 200], "haloColor": [255, 255, 255, 90], "haloSize": 2, "angle": 15, "futureSetting": 3,
                  "font": { "family": "Serif", "size": 9, "style": "italic", "weight": "normal", "futureSetting": 4 } } },
              { "labelExpression": "[parcel_id]", "where": "area <= 5", "minScale": 10000, "futureSetting": 5 }
            ]
            """)
    };
}
