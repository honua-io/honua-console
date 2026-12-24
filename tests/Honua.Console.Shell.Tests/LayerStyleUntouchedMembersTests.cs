using System.Text.Json.Nodes;
using Bunit;
using Honua.Console.Shell.Components.Operate;
using Honua.Console.Shell.Models;
using static Honua.Console.Shell.Tests.LayerStyleEditorHost;
using static Honua.Console.Shell.Tests.StoredDrawings;

namespace Honua.Console.Shell.Tests;

public sealed class LayerStyleUntouchedMembersTests
{
    private const string UniqueValues = """
        { "type": "uniqueValue", "field1": "zoning", "futureSetting": 1,
          "uniqueValueInfos": [
            { "value": 7, "futureSetting": 2, "symbol": { "type": "esriSFS", "style": "esriSFSSolid", "color": [10, 20, 30], "futureSetting": 3 } },
            { "value": "R-2", "label": "Homes", "futureSetting": 4,
              "symbol": { "type": "esriSFS", "style": "esriSFSSolid", "color": [10, 20, 30, 201],
                "outline": { "type": "esriSLS", "style": "esriSLSDot", "color": [40, 50, 60, 128], "width": 1.257 } } },
            { "value": "R-3", "label": "No symbol", "futureSetting": 5 } ] }
        """;

    private const string SimpleSymbol = """
        { "type": "simple", "futureSetting": 1, "symbol": { "type": "esriSFS", "style": "esriSFSCross", "color": [10, 20, 30, 201], "futureSetting": 2 } }
        """;

    private const string WithoutSymbol = """{ "type": "simple", "futureSetting": 1 }""";

    public static TheoryData<string> Renderers => [UniqueValues, ClassBreaks, SimpleSymbol, WithoutSymbol];

    [Theory]
    [MemberData(nameof(Renderers))]
    public void ChangingTheTransparencyChangesNothingElse(string renderer)
    {
        var stored = Drawing(renderer);
        using var editor = new LayerStyleEditorHost(stored);

        editor.Page.Find("[data-style-transparency]").Change("40");

        AssertSameJson(With(stored, drawing => drawing["transparency"] = 40), editor.Save());
    }

    [Theory]
    [MemberData(nameof(Renderers))]
    public void ChangingTheLabelSizeChangesNothingElse(string renderer)
    {
        var stored = Drawing(renderer);
        using var editor = new LayerStyleEditorHost(stored);

        editor.Page.Find("[data-style-label-size]").Change("14");

        AssertSameJson(With(stored, drawing => drawing["labelingInfo"]![0]!["symbol"]!["font"]!["size"] = 14), editor.Save());
    }

    [Theory]
    [InlineData(UniqueValues, 0, "[255, 0, 0]")]
    [InlineData(UniqueValues, 1, "[255, 0, 0, 201]")]
    [InlineData(ClassBreaks, 0, "[255, 0, 0, 201]")]
    [InlineData(ClassBreaks, 1, "[255, 0, 0]")]
    public void ChangingOneColourChangesNothingElse(string renderer, int row, string color)
    {
        var (rows, rowAttribute) = renderer == UniqueValues ? ("uniqueValueInfos", "data-style-unique-row") : ("classBreakInfos", "data-style-break-row");
        var stored = Drawing(renderer);
        using var editor = new LayerStyleEditorHost(stored);

        editor.Page.Find($"[{rowAttribute}='{row}'] input[type=color]").Change("#ff0000");

        AssertSameJson(
            With(stored, drawing => drawing["renderer"]![rows]![row]!["symbol"]!["color"] = JsonNode.Parse(color)),
            editor.Save());
    }

    [Fact]
    public void ChangingTheOpacityKeepsTheColourAndTheMissingOutline()
    {
        var stored = Drawing(SimpleSymbol);
        using var editor = new LayerStyleEditorHost(stored);

        editor.Page.Find("[data-style-opacity]").Change("50");

        AssertSameJson(
            With(stored, drawing => drawing["renderer"]!["symbol"]!["color"] = new JsonArray(10, 20, 30, 127)),
            editor.Save());
    }

    [Fact]
    public void ChangingTheHaloColourKeepsItsOpacity()
    {
        var stored = Drawing(SimpleSymbol);
        using var editor = new LayerStyleEditorHost(stored);

        editor.Page.Find("[data-style-label-halo-color]").Change("#ff0000");

        AssertSameJson(
            With(stored, drawing => drawing["labelingInfo"]![0]!["symbol"]!["haloColor"] = new JsonArray(255, 0, 0, 90)),
            editor.Save());
    }

    [Fact]
    public void AMissingOutlineIsAddedWhenItsWidthIsSet()
    {
        using var editor = new LayerStyleEditorHost(Drawing(SimpleSymbol));

        editor.Page.Find("[data-style-outline-width]").Change("2");

        Assert.Equal(2, (double)editor.Save()["renderer"]!["symbol"]!["outline"]!["width"]!);
    }

    [Fact]
    public void ValuesWithoutADefaultSymbolAreDrawnOnlyOnRequest()
    {
        using var editor = new LayerStyleEditorHost(Drawing(UniqueValues));

        Assert.Contains("not drawn", editor.Page.Find("[data-style-no-default-symbol]").TextContent, StringComparison.Ordinal);
        editor.Page.Find("[data-style-add-default-symbol]").Click();

        Assert.Equal("esriSFS", (string?)editor.Save()["renderer"]!["defaultSymbol"]!["type"]);
        Assert.Equal("Other", (string?)editor.Save()["renderer"]!["defaultLabel"]);
        Assert.Single(editor.Page.FindAll("[data-style-default-color]"));

        editor.Page.Find("[data-style-remove-default-symbol]").Click();
        AssertSameJson(Drawing(UniqueValues), editor.Save());
    }

    [Fact]
    public void AStoredLabelClassWithoutAFieldNamesNone()
    {
        var stored = Drawing(SimpleSymbol);
        stored["labelingInfo"]![0]!.AsObject().Remove("labelExpressionInfo");
        using var editor = new LayerStyleEditorHost(stored, fields: [new ConsoleLayerField { Name = "parcel_id", Type = "string" }]);

        Assert.Equal("Choose a field", editor.Page.Find("[data-style-label-field] option[selected]").TextContent);
        editor.Page.Find("[data-style-transparency]").Change("40");

        AssertSameJson(With(stored, drawing => drawing["transparency"] = 40), editor.Save());
    }

    [Fact]
    public void LearningTheGeometryAfterAnEditAddsNoSymbol()
    {
        var stored = Drawing(WithoutSymbol);
        using var editor = new LayerStyleEditorHost(stored, geometryType: string.Empty);

        editor.Page.Find("[data-style-transparency]").Change("40");
        editor.Page.Render(parameters => parameters.Add(panel => panel.GeometryType, "Point"));
        editor.Page.Find("[data-style-transparency]").Change("41");

        AssertSameJson(With(stored, drawing => drawing["transparency"] = 41), editor.Save());
    }

    [Fact]
    public void SavingAChangedDrawingSendsNoPopup()
    {
        using var editor = new LayerStyleEditorHost(Drawing(SimpleSymbol));

        editor.Page.Find("[data-style-transparency]").Change("40");
        editor.Save();

        Assert.Null(Assert.Single(editor.Edits).PopupInfoJson);
    }

    [Fact]
    public void SavingAChangedPopupSendsNoDrawing()
    {
        using var editor = new LayerStyleEditorHost(Drawing(SimpleSymbol));

        editor.Page.Find("[data-style-popup-title]").Change("Parcel");
        editor.Save();

        var edit = Assert.Single(editor.Edits);
        Assert.Contains("Parcel", edit.PopupInfoJson, StringComparison.Ordinal);
        Assert.Null(edit.DrawingInfoJson);
    }

    [Fact]
    public void SavingWithoutAChangeSendsNothing()
    {
        using var editor = new LayerStyleEditorHost(Drawing(SimpleSymbol));

        editor.Save();

        Assert.Empty(editor.Edits);
        Assert.Single(editor.Page.FindAll("[data-layer-style-unchanged]"));
        editor.Page.Find("[data-style-transparency]").Change("40");
        Assert.Empty(editor.Page.FindAll("[data-layer-style-unchanged]"));
    }

    [Theory]
    [InlineData("uniqueValue")]
    [InlineData("classBreaks")]
    public void ChoosingAnotherRendererReplacesOneTheBuilderHasNoControlsFor(string type)
    {
        using var editor = new LayerStyleEditorHost(Drawing("""{ "type": "heatmap", "field": "weight", "blurRadius": 10 }"""));

        editor.SelectRenderer(type);

        Assert.Equal(type, (string?)editor.Save()["renderer"]!["type"]);
    }

    [Fact]
    public void ARendererWithoutControlsIsKeptUntilItIsReplaced()
    {
        var stored = Drawing("""{ "type": "heatmap", "field": "weight", "blurRadius": 10 }""");
        using var editor = new LayerStyleEditorHost(stored);

        Assert.Contains("heatmap", editor.Page.Find("[data-style-kept-renderer]").TextContent, StringComparison.Ordinal);
        Assert.Empty(editor.Page.FindAll("[data-style-simple-editor]"));
        editor.Page.Find("[data-style-transparency]").Change("40");
        AssertSameJson(With(stored, drawing => drawing["transparency"] = 40), editor.Save());

        editor.Page.Find("[data-style-replace-renderer]").Click();
        editor.Page.Find("[data-style-fill-color]").Change("#ff0000");

        var renderer = editor.Save()["renderer"]!;
        Assert.Equal("simple", (string?)renderer["type"]);
        Assert.Equal(255, (int)renderer["symbol"]!["color"]![0]!);
    }

    [Theory]
    [InlineData("""{ "type": "simple", "symbol": SYMBOL }""")]
    [InlineData("""{ "type": "uniqueValue", "field1": "zoning", "uniqueValueInfos": [ { "value": "a", "symbol": SYMBOL } ] }""")]
    [InlineData("""{ "type": "classBreaks", "field": "size", "defaultSymbol": SYMBOL, "classBreakInfos": [ { "classMaxValue": 5, "symbol": SYMBOL } ] }""")]
    public void ASymbolWithoutControlsOffersNone(string renderer)
    {
        var stored = Drawing(renderer.Replace("SYMBOL", """{ "type": "esriPMS", "url": "pin.png", "width": 12, "height": 9 }""", StringComparison.Ordinal));
        using var editor = new LayerStyleEditorHost(stored, "Point");

        var builder = editor.Page.FindComponent<LayerStyleRendererEditor>();
        Assert.NotEmpty(builder.FindAll("[data-style-kept-symbol]"));
        Assert.Empty(builder.FindAll("input[type=color]"));
        editor.Page.Find("[data-style-transparency]").Change("40");
        AssertSameJson(With(stored, drawing => drawing["transparency"] = 40), editor.Save());
    }
}
