using System.Text.Json.Nodes;
using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Components.Operate;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed class SharedStyleSaveBlockTests
{
    private const string LayerStyle = SharedStyleServer.LayerResourceId;
    private const string CatalogStyle = "shared";
    private const string RendererMode = "Esri";
    private const string MapLibreMode = "MapLibre";

    [Fact]
    public void RendererModeRefusesAStyleWithLabelsFurtherLayersAndZoomRules()
    {
        var server = new SharedStyleServer { Stored = PlainFill() };
        Layer(server.Stored)["minzoom"] = 9;
        Layers(server.Stored).Add(new JsonObject { ["id"] = "parcel-labels", ["type"] = "symbol", ["source"] = "layer-3", ["source-layer"] = "layer", ["layout"] = new JsonObject { ["text-field"] = "{name}" } });
        Layers(server.Stored).Add(new JsonObject { ["id"] = "roads", ["type"] = "line", ["source"] = "layer-3", ["source-layer"] = "layer", ["paint"] = new JsonObject { ["line-color"] = "#ff0000" } });
        using var context = Context(server);
        var page = OpenAndEdit(context, LayerStyle, RendererMode);

        page.Find("[data-style-save]").Click();

        Assert.Empty(server.Writes);
        page.WaitForAssertion(() => Assert.Equal(3, page.FindAll("[data-style-save-losses] li").Count));
        var losses = page.Find("[data-style-save-losses]").TextContent;
        Assert.Contains("“minzoom” of the layer “layer-3-fill”", losses, StringComparison.Ordinal);
        Assert.Contains("the layer “parcel-labels” (symbol)", losses, StringComparison.Ordinal);
        Assert.Contains("the layer “roads” (line)", losses, StringComparison.Ordinal);
        Assert.Equal("true", page.Find("[data-shared-style-editor]").GetAttribute("data-style-dirty"));
        Assert.Contains("edited", page.Find("[data-style-content]").GetAttribute("value"), StringComparison.Ordinal);
    }

    public static TheoryData<string, string, string> PartsTheRendererModeLoses => new()
    {
        { "glyphs", "\"https://fonts.example/{fontstack}/{range}.pbf\"", "“glyphs”" },
        { "sprite", "\"https://sprites.example/a\"", "“sprite”" },
        { "futureSetting", "{}", "“futureSetting”" },
        { "name", "\"Evening map\"", "“Evening map”" },
        { "metadata", "{\"owner\":\"planning\"}", "“owner”" },
        { "metadata", "{\"honua:geoservicesSymbology\":{\"default\":{\"label\":\"All\",\"futureSetting\":1}}}", "“honua:geoservicesSymbology”" },
        { "sources/parks", "{\"type\":\"geojson\",\"data\":{}}", "“parks”" },
        { "sources/layer-3/attribution", "\"County\"", "“attribution”" },
        { "layers/0/id", "\"parcels\"", "“parcels”" },
        { "layers/0/maxzoom", "14", "“maxzoom”" },
        { "layers/0/source-layer", "null", "“source-layer”" },
        { "layers/0/filter", "[\"==\",[\"get\",\"zone\"],\"R\"]", "“filter”" },
        { "layers/0/metadata", "{}", "“metadata”" },
        { "layers/0/futureSetting", "1", "“futureSetting”" },
        { "layers/0/layout", "{\"visibility\":\"none\"}", "“visibility”" },
        { "layers/0/layout", "{\"fill-sort-key\":1}", "“fill-sort-key”" },
        { "layers/0/paint/fill-antialias", "false", "“fill-antialias”" },
        { "layers/0/paint/fill-pattern", "\"hatch\"", "“fill-pattern”" },
        { "layers/0/paint/fill-color", "[\"interpolate\",[\"linear\"],[\"get\",\"v\"],0,\"#fff\",9,\"#000\"]", "“fill-color”" },
        { "layers/0/paint/fill-color", "\"notacolour\"", "“fill-color”" },
        { "layers/0/paint/fill-opacity", "[\"get\",\"o\"]", "“fill-opacity”" },
        { "layers/0/paint/fill-outline-color", "\"#112233\"", "“fill-outline-color”" },
        { "layers/1/paint/line-blur", "2", "“line-blur”" },
        { "layers/1/paint/line-dasharray", "[7,3]", "“line-dasharray”" },
        { "layers/1/paint/line-width", "3", "“line-width”" },
        { "layers/1/minzoom", "12", "“minzoom”" }
    };

    [Theory]
    [MemberData(nameof(PartsTheRendererModeLoses))]
    public void RendererModeNamesEachPartItCannotKeep(string path, string json, string named)
    {
        var server = new SharedStyleServer { Stored = PlainFill() };
        Set(server.Stored, path, JsonNode.Parse(json));
        using var context = Context(server);
        var page = OpenAndEdit(context, LayerStyle, RendererMode);

        page.Find("[data-style-save]").Click();

        Assert.Empty(server.Writes);
        page.WaitForAssertion(() => Assert.Contains(named, page.Find("[data-style-save-losses]").TextContent, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("minzoom", 4)]
    [InlineData("maxzoom", 14)]
    public void RendererModeKeepsTheSourceZoomRangeOfACatalogStyle(string member, int zoom)
    {
        var server = new SharedStyleServer { Stored = PlainFill() };
        server.Stored["name"] = CatalogStyle;
        Set(server.Stored, $"sources/layer-3/{member}", zoom);
        using var context = Context(server);
        var page = OpenAndEdit(context, CatalogStyle, RendererMode);

        page.Find("[data-style-save]").Click();

        Assert.Empty(server.Writes);
        page.WaitForAssertion(() => Assert.Contains($"“{member}”", page.Find("[data-style-save-losses]").TextContent, StringComparison.Ordinal));
    }

    [Fact]
    public void RendererModeRefusesALayerWithoutASourceLayer()
    {
        var server = new SharedStyleServer { Stored = PlainFill() };
        Layer(server.Stored).Remove("source-layer");
        using var context = Context(server);
        var page = OpenAndEdit(context, LayerStyle, RendererMode);

        page.Find("[data-style-save]").Click();

        Assert.Empty(server.Writes);
        page.WaitForAssertion(() => Assert.Contains("names no source-layer", page.Find("[data-style-save-losses]").TextContent, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("esriSLS", """{"id":"layer-3-line","type":"line","source":"layer-3","source-layer":"layer","paint":{"line-color":"#2D69A5","line-width":6}}""", "“line-width”")]
    [InlineData("esriSLS", """{"id":"layer-3-line","type":"line","source":"layer-3","source-layer":"layer","paint":{"line-color":"#2D69A5"}}""", "the unset “line-width”")]
    [InlineData("esriSMS", """{"id":"layer-3-circle","type":"circle","source":"layer-3","source-layer":"layer","paint":{"circle-color":"#2D69A5"}}""", "the unset “circle-radius”")]
    [InlineData("esriSMS", """{"id":"layer-3-circle","type":"circle","source":"layer-3","source-layer":"layer","paint":{"circle-color":"#2D69A5","circle-radius":4,"circle-stroke-color":"#fff"}}""", "the unset “circle-stroke-width”")]
    public void RendererModeRefusesASizeTheRendererShowsDifferently(string symbolType, string layer, string named)
    {
        var server = new SharedStyleServer { Stored = PlainFill(), Renderer = SharedStyleServer.SimpleRenderer(symbolType) };
        server.Stored["layers"] = new JsonArray(JsonNode.Parse(layer));
        using var context = Context(server);
        var page = OpenAndEdit(context, LayerStyle, RendererMode);

        page.Find("[data-style-save]").Click();

        Assert.Empty(server.Writes);
        page.WaitForAssertion(() => Assert.Contains(named, page.Find("[data-style-save-losses]").TextContent, StringComparison.Ordinal));
    }

    // A line layer on polygons is not what the server reads as the layer's drawing; it would store a default fill.
    [Fact]
    public void RendererModeRefusesAStyleTheRendererDoesNotShow()
    {
        var server = new SharedStyleServer { Stored = PlainFill() };
        Layers(server.Stored).RemoveAt(0);
        using var context = Context(server);
        var page = OpenAndEdit(context, LayerStyle, RendererMode);

        page.Find("[data-style-save]").Click();

        Assert.Empty(server.Writes);
        page.WaitForAssertion(() => Assert.Contains("the layer “layer-3-outline” (line)", page.Find("[data-style-save-losses]").TextContent, StringComparison.Ordinal));
    }

    [Fact]
    public void RendererModeRefusesClassesItCannotVerify()
    {
        var server = new SharedStyleServer { Stored = PlainFill(), Renderer = """{"renderer":{"type":"uniqueValue","field1":"zone","uniqueValueInfos":[]}}""" };
        Set(server.Stored, "layers/0/paint/fill-color", JsonNode.Parse("""["match",["get","zone"],"R","#ff0000","#cccccc"]"""));
        using var context = Context(server);
        var page = OpenAndEdit(context, LayerStyle, RendererMode);

        page.Find("[data-style-save]").Click();

        Assert.Empty(server.Writes);
        page.WaitForAssertion(() => Assert.Contains("by attribute value", page.Find("[data-style-save-losses]").TextContent, StringComparison.Ordinal));
    }

    public static TheoryData<string, string> PlainStyles => new()
    {
        { "esriSFS", """[{"id":"layer-3-fill","type":"fill","source":"layer-3","source-layer":"layer","paint":{"fill-color":"#2D69A5","fill-opacity":0.4}},{"id":"layer-3-outline","type":"line","source":"layer-3","source-layer":"layer","paint":{"line-color":"#1A4D80","line-width":0.75,"line-opacity":0.8,"line-dasharray":[4,2]}}]""" },
        { "esriSFS", """[{"id":"layer-3-fill","type":"fill","source":"layer-3","source-layer":"layer","layout":{"visibility":"visible"},"paint":{"fill-color":"rgba(45,105,165,0.502)","fill-outline-color":"red"}}]""" },
        { "esriSLS", """[{"id":"layer-3-line","type":"line","source":"layer-3","source-layer":"layer","paint":{"line-color":"#2D69A5","line-width":2,"line-opacity":0.9}}]""" },
        { "esriSMS", """[{"id":"layer-3-circle","type":"circle","source":"layer-3","source-layer":"layer","paint":{"circle-color":"#2D69A5","circle-radius":4,"circle-stroke-color":"#FFFFFF","circle-stroke-width":1,"circle-opacity":0.85}}]""" },
        { "esriSMS", """[{"id":"layer-3-circle","type":"circle","source":"layer-3","source-layer":"layer","paint":{"circle-color":"#2D69A5","circle-radius":4,"circle-stroke-opacity":0.7}}]""" }
    };

    [Theory]
    [MemberData(nameof(PlainStyles))]
    public void RendererModeSavesAPlainStyle(string symbolType, string layers)
    {
        var server = new SharedStyleServer { Stored = PlainFill(), Renderer = SharedStyleServer.SimpleRenderer(symbolType) };
        server.Stored["layers"] = JsonNode.Parse(layers);
        server.Stored["metadata"] = JsonNode.Parse("""{"honua:geoservicesSymbology":{"default":{"label":"Parcels","markerStyle":"esriSMSSquare"}}}""");
        using var context = Context(server);
        var page = OpenAndEdit(context, LayerStyle, RendererMode);

        page.Find("[data-style-save]").Click();

        page.WaitForAssertion(() => Assert.Contains("edited", Assert.Single(server.Writes), StringComparison.Ordinal));
        Assert.Empty(page.FindAll("[data-style-save-block]"));
    }

    [Fact]
    public void RendererModeRefusesWhenTheStoredStyleChangedAfterTheLoad()
    {
        var server = new SharedStyleServer { Stored = PlainFill() };
        using var context = Context(server);
        var page = OpenAndEdit(context, LayerStyle, RendererMode);
        server.EntityTag = "\"style-v8\"";

        page.Find("[data-style-save]").Click();

        Assert.Empty(server.Writes);
        page.WaitForAssertion(() => Assert.Contains("changed after it was loaded", page.Find("[data-style-save-block]").TextContent, StringComparison.Ordinal));
    }

    [Fact]
    public void RendererModeRefusesWhenTheStoredStyleCannotBeRead()
    {
        var server = new SharedStyleServer { Stored = PlainFill() };
        using var context = Context(server);
        var page = OpenAndEdit(context, LayerStyle, RendererMode);
        server.MapLibreReadable = false;

        page.Find("[data-style-save]").Click();

        Assert.Empty(server.Writes);
        page.WaitForAssertion(() => Assert.Contains("could not read the stored style", page.Find("[data-style-save-block]").TextContent, StringComparison.Ordinal));
        server.MapLibreReadable = true;
        page.Find("[data-style-save]").Click();
        page.WaitForAssertion(() => Assert.Single(server.Writes));
    }

    [Theory]
    [InlineData(LayerStyle, MapLibreMode)]
    [InlineData(LayerStyle, RendererMode)]
    [InlineData("style-layer-3", MapLibreMode)]
    public void SavingRefusesToRemoveTheLayersOwnDrawingSettings(string styleId, string mode)
    {
        var server = new SharedStyleServer { Stored = PlainFill(), LayerDrawing = JsonNode.Parse("""{"renderer":{"type":"uniqueValue"},"transparency":20,"labelingInfo":[{}],"scaleSymbols":true}""") };
        using var context = Context(server);
        var page = OpenAndEdit(context, styleId, mode);

        page.Find("[data-style-save]").Click();

        Assert.Empty(server.Writes);
        page.WaitForAssertion(() => Assert.Equal(4, page.FindAll("[data-style-save-losses] li").Count));
        var losses = page.Find("[data-style-save-losses]").TextContent;
        Assert.Contains("the map labels", losses, StringComparison.Ordinal);
        Assert.Contains("“scaleSymbols”", losses, StringComparison.Ordinal);
        Assert.EndsWith("/operate/layers/3/style", page.Find("[data-style-layer-drawing-link]").GetAttribute("href"), StringComparison.Ordinal);
        Assert.Contains("edited", page.Find("[data-style-content]").GetAttribute("value"), StringComparison.Ordinal);
    }

    [Fact]
    public void TheSaveGoesThroughOnceTheDrawingSettingsAreClearedOnTheLayer()
    {
        var server = new SharedStyleServer { Stored = PlainFill(), LayerDrawing = JsonNode.Parse("""{"renderer":{"type":"simple"}}""") };
        using var context = Context(server);
        var page = OpenAndEdit(context, LayerStyle, MapLibreMode);
        page.Find("[data-style-save]").Click();
        page.WaitForAssertion(() => Assert.Single(page.FindAll("[data-style-save-block]")));

        var layerPage = context.Render<LayerStyleBuilderPanel>(parameters => parameters
            .Add(panel => panel.ResourceId, "3")
            .Add(panel => panel.GeometryType, "Polygon"));
        layerPage.Find("[data-layer-style-drawing]").Change(string.Empty);
        layerPage.Find("[data-layer-style-save]").Click();
        page.Find("[data-style-save]").Click();

        page.WaitForAssertion(() => Assert.Single(server.Writes));
        Assert.Empty(page.FindAll("[data-style-save-block]"));
    }

    [Fact]
    public void SavingRefusesWhenTheDrawingSettingsCannotBeRead()
    {
        var server = new SharedStyleServer { Stored = PlainFill(), LayerDrawingReadable = false };
        using var context = Context(server);
        var page = OpenAndEdit(context, LayerStyle, MapLibreMode);

        page.Find("[data-style-save]").Click();

        Assert.Empty(server.Writes);
        page.WaitForAssertion(() => Assert.Contains("could not check whether it has any", page.Find("[data-style-save-block]").TextContent, StringComparison.Ordinal));
    }

    [Fact]
    public void ACatalogStyleSavesWithoutTouchingTheDrawingSettingsOfItsLayers()
    {
        var server = new SharedStyleServer { Stored = PlainFill(), LayerDrawing = JsonNode.Parse("""{"renderer":{"type":"simple"}}""") };
        Layer(server.Stored)["minzoom"] = 9;
        using var context = Context(server);
        var page = OpenAndEdit(context, CatalogStyle, MapLibreMode);

        page.Find("[data-style-save]").Click();

        page.WaitForAssertion(() => Assert.Single(server.Writes));
        Assert.Empty(server.LayerDrawingReads);
    }

    private static JsonObject PlainFill() => JsonNode.Parse("""
        {
          "version": 8, "name": "Parcels",
          "sources": { "layer-3": { "type": "vector", "tiles": ["https://honua.example/tiles/3/{z}/{x}/{y}.mvt?generation=1"], "minzoom": 0, "maxzoom": 18 } },
          "layers": [
            { "id": "layer-3-fill", "type": "fill", "source": "layer-3", "source-layer": "layer", "paint": { "fill-color": "#2D69A5", "fill-opacity": 0.4 } },
            { "id": "layer-3-outline", "type": "line", "source": "layer-3", "source-layer": "layer", "paint": { "line-color": "#1A4D80", "line-width": 0.75 } }
          ]
        }
        """)!.AsObject();

    private static JsonArray Layers(JsonObject style) => style["layers"]!.AsArray();

    private static JsonObject Layer(JsonObject style) => Layers(style)[0]!.AsObject();

    private static void Set(JsonObject style, string path, JsonNode? value)
    {
        var steps = path.Split('/');
        JsonNode owner = style;
        foreach (var step in steps[..^1])
        {
            owner = owner is JsonArray array ? array[int.Parse(step, System.Globalization.CultureInfo.InvariantCulture)]! : owner[step]!;
        }

        owner[steps[^1]] = value;
    }

    private static BunitContext Context(SharedStyleServer server)
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.JSInterop.SetupModule("./_content/Honua.Console.Shell/unsaved-changes-guard.js").Mode = JSRuntimeMode.Loose;
        context.Services.AddSingleton<IConsoleNotificationService, ConsoleNotificationService>();
        context.Services.AddSingleton<IStudioMapStyleCatalogDataSource>(new HonuaServerStudioMapStyleCatalogDataSource(
            new HonuaOgcStylesHttpClient(new HttpClient(server), new HonuaOgcStylesClientOptions(new Uri("https://server.example"), AuthorityBindingSupported: true)),
            new SingleOperatorValidator()));
        var admin = new HonuaAdminOperateHttpClient(new HttpClient(server), new HonuaAdminOperateClientOptions(new Uri("https://server.example"), "test-key"));
        context.Services.AddSingleton<IHonuaAdminOperateClient>(admin);
        context.Services.AddSingleton<IOperateLayerStyleOverrideDataSource>(new ServerOperateLayerStyleOverrideDataSource(
            new DatasetDataSource(layers: [new(3, "Parcels", "Polygon", SharedStyleServer.ConsoleLayerId, "Parcels")]),
            admin));
        return context;
    }

    private static IRenderedComponent<StudioStyleEditorPage> OpenAndEdit(BunitContext context, string styleId, string mode)
    {
        var page = context.Render<StudioStyleEditorPage>(parameters => parameters.Add(component => component.StyleId, styleId));
        page.Find("[data-style-mode]").Change(mode);
        page.WaitForAssertion(() => Assert.False(page.Find("[data-style-save]").HasAttribute("disabled")));
        page.Find("[data-style-content]").Input("""{"edited":true}""");
        return page;
    }
}
