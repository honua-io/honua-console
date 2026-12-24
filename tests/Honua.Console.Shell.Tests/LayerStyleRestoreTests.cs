using System.Text.Json.Nodes;
using Bunit;
using Honua.Console.Shell.Components.Operate;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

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
        using var editor = new StyleEditor(stored);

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
        using var editor = new StyleEditor(stored);

        editor.SelectRenderer("simple");
        editor.SelectRenderer("uniqueValue");
        editor.Page.Find("[data-style-unique-row=\"0\"] input[type=color]").Change("#ff0000");

        var expected = stored.DeepClone();
        var symbol = expected["renderer"]!["uniqueValueInfos"]![0]!["symbol"]!;
        var saved = editor.Save();
        symbol["color"] = new JsonArray(255, 0, 0, saved["renderer"]!["uniqueValueInfos"]![0]!["symbol"]!["color"]![3]!.DeepClone());
        symbol["outline"]!["color"] = saved["renderer"]!["uniqueValueInfos"]![0]!["symbol"]!["outline"]!["color"]!.DeepClone();
        AssertSameJson(expected, saved);
    }

    [Fact]
    public void EachRendererTypeKeepsTheEditsMadeToIt()
    {
        using var editor = new StyleEditor(Drawing(SimpleRenderer));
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
        using var editor = new StyleEditor(stored);

        editor.TurnLabelsOff();
        Assert.False(editor.Save().ContainsKey("labelingInfo"));
        editor.TurnLabelsOn();

        AssertSameJson(stored["labelingInfo"], editor.Save()["labelingInfo"]);
    }

    [Fact]
    public void LabelsComeBackWhenTheRendererTypeChangedWhileTheyWereOff()
    {
        var stored = Drawing(UniqueValueRenderer);
        using var editor = new StyleEditor(stored);

        editor.TurnLabelsOff();
        editor.SelectRenderer("simple");
        editor.TurnLabelsOn();
        editor.SelectRenderer("uniqueValue");

        AssertSameJson(stored, editor.Save());
    }

    [Fact]
    public void ClearingTheDrawingAlsoForgetsItsRenderers()
    {
        using var editor = new StyleEditor(Drawing(UniqueValueRenderer));

        editor.Page.Find("[data-layer-style-drawing]").Change(string.Empty);
        editor.SelectRenderer("uniqueValue");

        Assert.False(editor.Save()["renderer"]!.AsObject().ContainsKey("field2"));
    }

    [Fact]
    public void TextThatNamesTheRendererTwiceCanBeCorrected()
    {
        var stored = Drawing(UniqueValueRenderer);
        using var editor = new StyleEditor(stored);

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

    private static void AssertSameJson(JsonNode? expected, JsonNode? actual) =>
        Assert.True(JsonNode.DeepEquals(expected, actual), $"Expected: {expected}\nActual: {actual}");

    private sealed class StyleEditor : IDisposable
    {
        private readonly BunitContext _context = new();
        private readonly SingleLayer _layer;

        public StyleEditor(JsonObject stored)
        {
            _layer = new SingleLayer(stored.ToJsonString());
            _context.Services.AddSingleton<IConsoleNotificationService, ConsoleNotificationService>();
            _context.Services.AddSingleton<IOperateLayerStyleOverrideDataSource>(_layer);
            _context.Services.AddSingleton<IStudioMapStyleCatalogDataSource>(new TestMapStyles());
            Page = _context.Render<LayerStyleBuilderPanel>(parameters => parameters
                .Add(panel => panel.ResourceId, "res-parcels")
                .Add(panel => panel.GeometryType, "Polygon"));
        }

        public IRenderedComponent<LayerStyleBuilderPanel> Page { get; }

        public string? SelectedRenderer => Page.Find("[data-style-renderer-type][aria-checked=true]").GetAttribute("data-style-renderer-type");

        public void SelectRenderer(string type) => Page.Find($"[data-style-renderer-type={type}]").Click();

        public void TurnLabelsOn() => Page.Find("[data-style-labels-enabled]").Change(true);

        public void TurnLabelsOff() => Page.Find("[data-style-labels-enabled]").Change(false);

        public JsonObject Save()
        {
            Page.Find("[data-layer-style-save]").Click();
            return JsonNode.Parse(_layer.SavedDrawing!)!.AsObject();
        }

        public void Dispose() => _context.Dispose();
    }

    private sealed class SingleLayer(string drawing) : IOperateLayerStyleOverrideDataSource
    {
        public string? SavedDrawing { get; private set; }

        public Task<OperateLayerStyleOverrideView> GetOverridesAsync(string resourceId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new OperateLayerStyleOverrideView(resourceId, [new OperateLayerStyleOverride("9", "maui", "Parcels", DrawingInfoJson: drawing)]));

        public Task<OperateLayerStyleOverrideSaveResult> SaveOverrideAsync(OperateLayerStyleOverrideEdit edit, CancellationToken cancellationToken = default)
        {
            SavedDrawing = edit.DrawingInfoJson;
            return Task.FromResult(new OperateLayerStyleOverrideSaveResult(true));
        }
    }
}
