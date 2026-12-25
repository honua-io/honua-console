using System.Text.Json.Nodes;
using Bunit;
using Honua.Console.Shell.Pages;
using static Honua.Console.IntegrationTests.SharedStyleEditor;

namespace Honua.Console.IntegrationTests;

public sealed class SharedStyleStoredPartsTests
{
    private const string LayerStyle = SharedStyleServer.LayerResourceId;
    private const string CatalogStyle = "shared";
    private const string MirroredStyle = "style-layer-3";

    [Fact]
    public void AColourChangeStoresTheAddressesAndZoomRangeOfTheStoredStyle()
    {
        var stored = Style("/tiles/3/{z}/{x}/{y}.mvt");
        stored["sprite"] = "/sprites/parcels";
        stored["sources"]!["layer-3"]!["maxzoom"] = 22;
        var served = Style("https://server.example/tiles/3/{z}/{x}/{y}.mvt?generation=7");
        served["sprite"] = "https://server.example/sprites/parcels";
        served["glyphs"] = "https://server.example/fonts/{fontstack}/{range}.pbf";
        var server = new SharedStyleServer { Stored = served, StoredAsWritten = stored };
        using var context = Context(server);
        var page = Open(context, LayerStyle, MapLibreMode);

        page.Find($"[{FillControl}]").Change("#abcdef");
        Save(page);

        page.WaitForAssertion(() => Assert.Single(server.Writes));
        SetColor(stored, "#abcdef");
        AssertSameJson(stored, JsonNode.Parse(server.Writes[0]));
    }

    [Fact]
    public void AnAddressThatWasChangedIsStoredAsWritten()
    {
        var server = new SharedStyleServer { Stored = Style("https://server.example/tiles/3/{z}/{x}/{y}.mvt"), StoredAsWritten = Style("/tiles/3/{z}/{x}/{y}.mvt") };
        using var context = Context(server);
        var page = Open(context, LayerStyle, MapLibreMode);
        var edited = Style("https://tiles.example/{z}/{x}/{y}.mvt");

        page.Find("[data-style-content]").Input(edited.ToJsonString());
        Save(page);

        page.WaitForAssertion(() => Assert.Single(server.Writes));
        AssertSameJson(edited, JsonNode.Parse(server.Writes[0]));
    }

    [Fact]
    public void ACatalogStyleKeepsAddressesOnTheServerFreeOfItsHost()
    {
        var served = Style("https://server.example/tiles/3/{z}/{x}/{y}.mvt");
        served["glyphs"] = "https://fonts.example/{fontstack}/{range}.pbf";
        var server = new SharedStyleServer { Stored = served };
        using var context = Context(server);
        var page = Open(context, CatalogStyle, MapLibreMode);

        page.Find($"[{FillControl}]").Change("#abcdef");
        Save(page);

        page.WaitForAssertion(() => Assert.Single(server.Writes));
        var expected = Style("/tiles/3/{z}/{x}/{y}.mvt");
        expected["glyphs"] = "https://fonts.example/{fontstack}/{range}.pbf";
        SetColor(expected, "#abcdef");
        AssertSameJson(expected, JsonNode.Parse(server.Writes[0]));
    }

    [Theory]
    [InlineData(MapLibreMode)]
    [InlineData(RendererMode)]
    public void AStyleThatWasLoadedInPartIsNotSaved(string mode)
    {
        var stored = Style("/tiles/3/{z}/{x}/{y}.mvt");
        stored["metadata"] = new JsonObject { ["owner"] = "planning" };
        stored["sources"]!["layer-3"]!["promoteId"] = "parcel_id";
        stored["layers"]![0]!["paint"]!["fill-opacity"] = 0.5;
        stored["layers"]!.AsArray().Add(new JsonObject { ["id"] = "roads", ["type"] = "line" });
        var server = new SharedStyleServer { Stored = Style("/tiles/3/{z}/{x}/{y}.mvt"), StoredAsWritten = stored };
        using var context = Context(server);
        var page = Open(context, LayerStyle, mode);
        page.Find("[data-style-content]").Input("""{"edited":true}""");

        Save(page);

        page.WaitForAssertion(() => Assert.Equal(
            ["“metadata” of the style", "“promoteId” of the source “layer-3”", "“fill-opacity” of the layer “layer-3-fill”", "the layer “roads”"],
            page.FindAll("[data-style-save-losses] li").Select(loss => loss.TextContent)));
        Assert.Empty(server.Writes);
        Assert.Contains("edited", page.Find("[data-style-content]").GetAttribute("value"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(MapLibreMode)]
    [InlineData(RendererMode)]
    public void AStyleIsComparedWithTheCopyThatWasEdited(string mode)
    {
        var whole = Style("/tiles/3/{z}/{x}/{y}.mvt");
        whole["layers"]![0]!["paint"]!["fill-opacity"] = 0.5;
        var server = new SharedStyleServer { Stored = Style("/tiles/3/{z}/{x}/{y}.mvt"), StoredAsWritten = whole };
        using var context = Context(server);
        var page = Open(context, LayerStyle, mode);
        page.Find($"[{FillControl}]").Change("#abcdef");
        Save(page);
        page.WaitForAssertion(() => Assert.Single(page.FindAll("[data-style-save-block]")));

        server.Stored = whole;
        server.Renderer = server.Renderer.Replace("255", "128", StringComparison.Ordinal);
        Save(page);

        page.WaitForAssertion(() => Assert.Single(page.FindAll("[data-style-save-block]")));
        Assert.Empty(server.Writes);
        Assert.Contains(mode == MapLibreMode ? "#abcdef" : "171", page.Find("[data-style-content]").GetAttribute("value"), StringComparison.Ordinal);
        page.Find("[data-style-reload]").Click();
        page.Find($"[{FillControl}]").Change("#abcdef");
        Save(page);
        page.WaitForAssertion(() => Assert.Single(server.Writes));
    }

    [Theory]
    [InlineData(7)]
    [InlineData(2)]
    public void AMirroredStyleTheLayerNoLongerUsesIsNotComparedWithTheOneItUses(int layerStyleVersion)
    {
        var preset = Style("/tiles/9/{z}/{x}/{y}.mvt");
        SetColor(preset, "#112233");
        preset["layers"]!.AsArray().Add(new JsonObject { ["id"] = "roads", ["type"] = "line" });
        var server = new SharedStyleServer { Stored = Style("https://server.example/tiles/3/{z}/{x}/{y}.mvt"), StoredAsWritten = preset, LayerStyleVersion = layerStyleVersion };
        using var context = Context(server);
        var page = Open(context, MirroredStyle, MapLibreMode);

        page.Find($"[{FillControl}]").Change("#abcdef");
        Save(page);

        page.WaitForAssertion(() => Assert.Single(server.Writes));
        var expected = Style("/tiles/3/{z}/{x}/{y}.mvt");
        SetColor(expected, "#abcdef");
        AssertSameJson(expected, JsonNode.Parse(server.Writes[0]));
    }

    [Fact]
    public void AMirroredStyleWithAnotherVersionThanTheLayerStyleKeepsItsOwnZoomRange()
    {
        var layerStyle = Style("/tiles/3/{z}/{x}/{y}.mvt");
        layerStyle["sources"]!["layer-3"]!["maxzoom"] = 22;
        var server = new SharedStyleServer { Stored = Style("https://server.example/tiles/3/{z}/{x}/{y}.mvt"), StoredAsWritten = layerStyle, LayerStyleVersion = 2 };
        using var context = Context(server);
        var page = Open(context, MirroredStyle, MapLibreMode);

        page.Find($"[{FillControl}]").Change("#abcdef");
        Save(page);

        page.WaitForAssertion(() => Assert.Single(server.Writes));
        var expected = Style("/tiles/3/{z}/{x}/{y}.mvt");
        SetColor(expected, "#abcdef");
        AssertSameJson(expected, JsonNode.Parse(server.Writes[0]));
    }

    [Fact]
    public void RendererModeNamesWhatItWouldRemoveFromAMirroredStyleThatIsNotTheLayerStyle()
    {
        var style = Style("/tiles/3/{z}/{x}/{y}.mvt");
        style["sources"]!["layer-3"]!["minzoom"] = 5;
        style["sources"]!["layer-3"]!["maxzoom"] = 12;
        var server = MirroredStyleServer(style);
        using var context = Context(server);
        var page = Open(context, MirroredStyle, RendererMode);
        page.Find($"[{FillControl}]").Change("#abcdef");

        Save(page);

        page.WaitForAssertion(() => Assert.Equal(
            ["the style name “Parcels”", "“minzoom” of the source “layer-3”", "“maxzoom” of the source “layer-3”"],
            page.FindAll("[data-style-save-losses] li").Select(loss => loss.TextContent)));
        Assert.Empty(server.Writes);
    }

    [Fact]
    public void RendererModeSavesAPlainMirroredStyleThatIsNotTheLayerStyle()
    {
        var style = Style("/tiles/3/{z}/{x}/{y}.mvt");
        style["name"] = MirroredStyle;
        var server = MirroredStyleServer(style);
        using var context = Context(server);
        var page = Open(context, MirroredStyle, RendererMode);
        page.Find($"[{FillControl}]").Change("#abcdef");

        Save(page);

        page.WaitForAssertion(() => Assert.Single(server.Writes));
    }

    [Fact]
    public void ANewTileAddressKeepsTheZoomRangeSubmittedWithIt()
    {
        var stored = Style("/tiles/3/{z}/{x}/{y}.mvt");
        stored["sources"]!["layer-3"]!["maxzoom"] = 22;
        var server = new SharedStyleServer { Stored = Style("https://server.example/tiles/3/{z}/{x}/{y}.mvt"), StoredAsWritten = stored };
        using var context = Context(server);
        var page = Open(context, LayerStyle, MapLibreMode);
        var edited = Style("https://tiles.example/{z}/{x}/{y}.mvt");

        page.Find("[data-style-content]").Input(edited.ToJsonString());
        Save(page);

        page.WaitForAssertion(() => Assert.Single(server.Writes));
        AssertSameJson(edited, JsonNode.Parse(server.Writes[0]));
    }

    [Fact]
    public void AStyleIsNotSavedUntilItsStoredFormCanBeRead()
    {
        var server = new SharedStyleServer { Stored = Style("/tiles/3/{z}/{x}/{y}.mvt"), StoredAsWrittenReadable = false };
        using var context = Context(server);
        var page = Open(context, LayerStyle, MapLibreMode);
        page.Find($"[{FillControl}]").Change("#abcdef");

        Save(page);
        page.WaitForAssertion(() => Assert.Contains("complete here", page.Find("[data-style-save-block]").TextContent, StringComparison.Ordinal));
        Assert.Empty(server.Writes);

        server.StoredAsWrittenReadable = true;
        Save(page);
        page.WaitForAssertion(() => Assert.Single(server.Writes));
    }

    [Fact]
    public void RendererModeRefusesTheOutlineOfASeeThroughFill()
    {
        var style = Style("/tiles/3/{z}/{x}/{y}.mvt");
        style["layers"]![0]!["paint"] = JsonNode.Parse("""{"fill-color":"#2D69A5","fill-opacity":0.4,"fill-outline-color":"#112233"}""");
        var server = new SharedStyleServer { Stored = style };
        using var context = Context(server);
        var page = Open(context, LayerStyle, RendererMode);
        page.Find("[data-style-content]").Input(SharedStyleServer.SimpleRenderer("esriSFS"));

        Save(page);

        page.WaitForAssertion(() => Assert.Contains("the opacity of the outline", page.Find("[data-style-save-losses]").TextContent, StringComparison.Ordinal));
        Assert.Empty(server.Writes);
    }

    [Theory]
    [InlineData("""{"fill-color":"rgba(1,2,3,0.498)"}""", 126, 127)]
    [InlineData("""{"fill-color":"rgba(1,2,3,0.498)","fill-opacity":0.5}""", 63, 64)]
    [InlineData("""{"fill-color":"rgba(1,2,3,0.49)","fill-opacity":0.5}""", 62, 63)]
    [InlineData("""{"fill-color":"rgb(1,2,3,0.498)"}""", 126, 127)]
    public void AnUnchangedOpacityIsSentAsItIsStored(string fill, int servedAlpha, int storedAlpha)
    {
        var style = Style("/tiles/3/{z}/{x}/{y}.mvt");
        style["layers"]![0]!["paint"] = JsonNode.Parse(fill);
        style["layers"]!.AsArray().Add(new JsonObject { ["id"] = "layer-3-outline", ["type"] = "line", ["source"] = "layer-3", ["source-layer"] = "layer", ["paint"] = JsonNode.Parse("""{"line-color":"rgba(4,5,6,0.498)","line-width":0.75}""") });
        var renderer = JsonNode.Parse(SharedStyleServer.SimpleRenderer("esriSFS"))!;
        renderer["renderer"]!["symbol"]!["color"] = new JsonArray(1, 2, 3, servedAlpha);
        renderer["renderer"]!["symbol"]!["outline"]!["color"] = new JsonArray(4, 5, 6, 126);
        var server = new SharedStyleServer { Stored = style, Renderer = renderer.ToJsonString() };
        using var context = Context(server);
        var page = Open(context, LayerStyle, RendererMode);

        page.Find($"[{FillControl}]").Change("#abcdef");
        Save(page);

        page.WaitForAssertion(() => Assert.Single(server.Writes));
        renderer["renderer"]!["symbol"]!["color"] = new JsonArray(171, 205, 239, storedAlpha);
        renderer["renderer"]!["symbol"]!["outline"]!["color"]![3] = 127;
        AssertSameJson(renderer, JsonNode.Parse(server.Writes[0]));
    }

    [Fact]
    public void AStyleTheServerRefusesCanBeCorrectedAndSavedAgain()
    {
        var server = new SharedStyleServer { Stored = Style("/tiles/3/{z}/{x}/{y}.mvt"), RefusalDetail = "The color is not valid." };
        using var context = Context(server);
        var page = Open(context, CatalogStyle, MapLibreMode);
        page.Find("[data-style-content]").Input("""{"version":8,"sources":{},"layers":[{"id":"a"}]}""");
        Save(page);
        page.WaitForAssertion(() => Assert.Contains("The color is not valid.", page.Find("[data-style-result]").TextContent, StringComparison.Ordinal));

        server.RefusalDetail = null;
        Assert.False(page.Find("[data-style-content]").HasAttribute("readonly"));
        page.Find("[data-style-content]").Input("""{"version":8,"sources":{},"layers":[]}""");
        Save(page);

        page.WaitForAssertion(() => Assert.Equal(2, server.Writes.Count));
        Assert.Equal("""{"version":8,"sources":{},"layers":[]}""", server.Writes[1]);
    }

    private static void Save(IRenderedComponent<StudioStyleEditorPage> page) => page.Find("[data-style-save]").Click();

    private static SharedStyleServer MirroredStyleServer(JsonObject style)
    {
        var layerStyle = Style("/tiles/9/{z}/{x}/{y}.mvt");
        SetColor(layerStyle, "#112233");
        return new SharedStyleServer { Stored = style, StoredAsWritten = layerStyle, LayerStyleVersion = 2 };
    }

    private static JsonObject Style(string tiles) => new()
    {
        ["version"] = 8,
        ["name"] = "Parcels",
        ["sources"] = new JsonObject { ["layer-3"] = new JsonObject { ["type"] = "vector", ["tiles"] = new JsonArray(tiles), ["minzoom"] = 0, ["maxzoom"] = 18 } },
        ["layers"] = new JsonArray(new JsonObject
        {
            ["id"] = "layer-3-fill",
            ["type"] = "fill",
            ["source"] = "layer-3",
            ["source-layer"] = "layer",
            ["paint"] = new JsonObject { ["fill-color"] = "#2D69A5" }
        })
    };

    private static void SetColor(JsonObject style, string color) => style["layers"]![0]!["paint"]!["fill-color"] = color;
}
