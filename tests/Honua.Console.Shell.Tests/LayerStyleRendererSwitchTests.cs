using System.Text.Json.Nodes;
using Bunit;
using Honua.Console.Shell.Components.Operate;
using static Honua.Console.Shell.Tests.LayerStyleEditorHost;

namespace Honua.Console.Shell.Tests;

public sealed class LayerStyleRendererSwitchTests
{
    private const string Picture = """{ "type": "esriPMS", "url": "other.png", "imageData": "AAAA", "width": 12, "height": 9, "futureSetting": 1 }""";

    private const string Hatched = """
        { "type": "esriSFS", "style": "esriSFSCross", "color": [1, 2, 3, 40], "futureSetting": 1,
          "outline": { "type": "esriSLS", "style": "esriSLSDash", "color": [4, 5, 6, 70], "width": 0.4, "futureSetting": 2 } }
        """;

    private const string OtherValues = """ "defaultSymbol": SYMBOL, "defaultLabel": "Unzoned", """;

    private const string Members = """ "visualVariables": [ { "type": "sizeInfo", "field": "score" } ], "futureSetting": 3 """;

    private const string Simple = $$"""{ "type": "simple", "symbol": SYMBOL, "label": "Parcels", {{Members}} }""";

    private const string UniqueValue = $$"""
        { "type": "uniqueValue", "field1": "zoning", "field2": "district", {{OtherValues}}
          "uniqueValueInfos": [ { "value": "a", "symbol": SYMBOL } ], {{Members}} }
        """;

    private const string ClassBreaks = $$"""
        { "type": "classBreaks", "field": "size", "minValue": 1, "normalizationField": "area", {{OtherValues}}
          "classBreakInfos": [ { "classMaxValue": 5, "symbol": SYMBOL } ], {{Members}} }
        """;

    private const string Unmodeled = $$"""{ "type": "dotDensity", "symbol": SYMBOL, {{Members}} }""";

    private const string NewSimple = """{ "type": "simple", "symbol": NEW }""";

    private const string NewUniqueValue = $$"""
        { "type": "uniqueValue", "field1": "", {{OtherValues}} "uniqueValueInfos": [ { "symbol": NEW, "value": "", "label": "Category 1" } ] }
        """;

    private const string NewClassBreaks = $$"""
        { "type": "classBreaks", "field": "", "minValue": 0, {{OtherValues}}
          "classBreakInfos": [ { "symbol": NEW, "classMinValue": 0, "classMaxValue": 100, "label": "0 – 100" } ] }
        """;

    private const string DefaultOtherValues = """ "defaultSymbol": GREY, "defaultLabel": "Other", """;

    public static TheoryData<string, string, string> Switches => new()
    {
        { Simple, "uniqueValue", NewUniqueValue.Replace(OtherValues, DefaultOtherValues, StringComparison.Ordinal) },
        { Simple, "classBreaks", NewClassBreaks.Replace(OtherValues, DefaultOtherValues, StringComparison.Ordinal) },
        { UniqueValue, "simple", NewSimple },
        { UniqueValue, "classBreaks", NewClassBreaks },
        { ClassBreaks, "simple", NewSimple },
        { ClassBreaks, "uniqueValue", NewUniqueValue },
        { Unmodeled, "replace", NewSimple },
        { Unmodeled, "uniqueValue", NewUniqueValue.Replace(OtherValues, DefaultOtherValues, StringComparison.Ordinal) },
        { Unmodeled, "classBreaks", NewClassBreaks.Replace(OtherValues, DefaultOtherValues, StringComparison.Ordinal) }
    };

    [Theory]
    [MemberData(nameof(Switches))]
    public void ANewRendererKeepsAPictureForOtherValuesOnly(string stored, string choice, string expected) =>
        AssertSwitch(new(Picture, "Point"), new(stored, choice, expected));

    [Theory]
    [MemberData(nameof(Switches))]
    public void ANewRendererKeepsAHatchedFillForOtherValuesOnly(string stored, string choice, string expected) =>
        AssertSwitch(new(Hatched, "Polygon"), new(stored, choice, expected));

    [Theory]
    [InlineData(UniqueValue, "classBreaks")]
    [InlineData(ClassBreaks, "uniqueValue")]
    public void ANewRendererDrawsNoOtherValuesWhenTheReplacedOneDrewNone(string stored, string choice)
    {
        using var editor = new LayerStyleEditorHost(Drawing(stored.Replace(OtherValues, string.Empty, StringComparison.Ordinal), new(Picture, "Point")), "Point");

        Choose(editor, choice);

        Assert.Single(editor.Page.FindAll("[data-style-no-default-symbol]"));
        Assert.False(editor.Save()["renderer"]!.AsObject().ContainsKey("defaultSymbol"));
    }

    [Fact]
    public void TheNoteForgetsTheSymbolForOtherValuesWhenItIsRemoved()
    {
        var symbol = new StoredSymbol(Picture, "Point");
        using var editor = new LayerStyleEditorHost(Drawing(UniqueValue, symbol), symbol.GeometryType);
        Choose(editor, "classBreaks");

        editor.Page.Find("[data-style-remove-default-symbol]").Click();

        Assert.DoesNotContain("Apart from", editor.Page.Find("[data-style-new-renderer]").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void ADrawingWrittenAsTextIsNotCalledNew()
    {
        var symbol = new StoredSymbol(Picture, "Point");
        using var editor = new LayerStyleEditorHost(Drawing(UniqueValue, symbol), symbol.GeometryType);
        Choose(editor, "simple");

        editor.Page.Find("[data-layer-style-drawing]").Change(Drawing(Simple, symbol).ToJsonString());

        Assert.Empty(editor.Page.FindAll("[data-style-new-renderer]"));
    }

    private sealed record StoredSymbol(string Json, string GeometryType);

    private sealed record RendererSwitch(string Stored, string Choice, string Expected);

    private static void AssertSwitch(StoredSymbol symbol, RendererSwitch change)
    {
        var (stored, choice, expected) = change;
        using var editor = new LayerStyleEditorHost(Drawing(stored, symbol), symbol.GeometryType);

        Choose(editor, choice);

        var note = editor.Page.FindAll("[data-style-new-renderer]").Select(element => element.TextContent).FirstOrDefault();
        var shown = ShownRenderer(editor);
        var saved = editor.Save();
        AssertSameJson(Drawing(expected, symbol), saved);
        using var reopened = new LayerStyleEditorHost(saved, symbol.GeometryType);
        Assert.Equal(ShownRenderer(reopened), shown);
        Assert.NotNull(note);
        Assert.Equal(expected.Contains(OtherValues, StringComparison.Ordinal), note.Contains("Apart from the symbol for other values", StringComparison.Ordinal));
    }

    private static void Choose(LayerStyleEditorHost editor, string choice)
    {
        if (choice == "replace") editor.Page.Find("[data-style-replace-renderer]").Click();
        else editor.SelectRenderer(choice);
    }

    private static string[] ShownRenderer(LayerStyleEditorHost editor) => editor.Page.FindComponent<LayerStyleRendererEditor>()
        .FindAll("input, [data-style-kept-symbol], [data-style-no-default-symbol]")
        .Select(shown => shown.GetAttribute("value") ?? shown.TextContent.Trim())
        .ToArray();

    private static JsonObject Drawing(string renderer, StoredSymbol symbol)
    {
        var added = symbol.GeometryType == "Point"
            ? """{ "type": "esriSMS", "style": "esriSMSCircle", "color": [COLOR, 229], "size": 10, "outline": { "type": "esriSLS", "style": "esriSLSSolid", "color": [255, 255, 255, 255], "width": 1.5 } }"""
            : """{ "type": "esriSFS", "style": "esriSFSSolid", "color": [COLOR, 166], "outline": { "type": "esriSLS", "style": "esriSLSSolid", "color": [30, 58, 138, 255], "width": 1.5 } }""";
        return new JsonObject
        {
            ["renderer"] = JsonNode.Parse(renderer
                .Replace("SYMBOL", symbol.Json, StringComparison.Ordinal)
                .Replace("NEW", added.Replace("COLOR", "37, 99, 235", StringComparison.Ordinal), StringComparison.Ordinal)
                .Replace("GREY", added.Replace("COLOR", "148, 163, 184", StringComparison.Ordinal), StringComparison.Ordinal)),
            ["transparency"] = 35,
            ["futureSetting"] = new JsonObject { ["nested"] = "kept" },
            ["labelingInfo"] = JsonNode.Parse("""[ { "labelExpression": "[name]", "futureSetting": 1, "symbol": { "type": "esriTS", "haloSize": 3, "haloColor": [1, 2, 3, 90] } } ]""")
        };
    }
}
