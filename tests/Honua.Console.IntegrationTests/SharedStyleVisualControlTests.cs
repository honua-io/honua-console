using System.Globalization;
using System.Text.Json.Nodes;
using Bunit;
using Honua.Console.Shell.Pages;
using static Honua.Console.IntegrationTests.SharedStyleEditor;

namespace Honua.Console.IntegrationTests;

public sealed class SharedStyleVisualControlTests
{
    private const string Style = "shared";
    private const string Match = """["match",["get","zone"],"R","#ff0000","C","#00ff00","#cccccc"]""";
    private const string Step = """["step",["get","area"],"#eeeeee",100,"#888888",1000,"#111111"]""";
    private const string Interpolate = """["interpolate",["linear"],["zoom"],8,1,14,6]""";

    private static readonly Dictionary<string, Dictionary<string, string>> PropertyOfControl = new()
    {
        ["fill"] = new() { [FillControl] = "fill-color", [StrokeControl] = "fill-outline-color", [OpacityControl] = "fill-opacity" },
        ["line"] = new() { [StrokeControl] = "line-color", [OpacityControl] = "line-opacity", [WidthControl] = "line-width" },
        ["circle"] = new() { [FillControl] = "circle-color", [StrokeControl] = "circle-stroke-color", [OpacityControl] = "circle-opacity", [WidthControl] = "circle-stroke-width" }
    };

    private static readonly Dictionary<string, Dictionary<string, string>> PresetValues = new()
    {
        ["ocean"] = PresetOf("#2563eb", "#1e3a8a", "0.65", "1.5"),
        ["forest"] = PresetOf("#0f766e", "#134e4a", "0.7", "1.5"),
        ["amber"] = PresetOf("#d97706", "#78350f", "0.75", "2"),
        ["slate"] = PresetOf("#475569", "#1e293b", "0.6", "1"),
        ["coral"] = PresetOf("#dc2626", "#7f1d1d", "0.75", "2")
    };

    public static TheoryData<string, string, string> ClassStyleEdits()
    {
        var edits = new TheoryData<string, string, string>();
        foreach (var layerType in PropertyOfControl.Keys)
        {
            foreach (var classes in new[] { Match, Step })
            {
                foreach (var control in Controls.Concat(Presets))
                {
                    edits.Add(layerType, classes, control);
                }
            }
        }

        return edits;
    }

    [Theory]
    [MemberData(nameof(ClassStyleEdits))]
    public void AControlOnAClassStyleChangesOnlyItsOwnProperty(string layerType, string classes, string control)
    {
        var stored = ClassStyle(layerType, classes);
        var expected = stored.DeepClone().AsObject();
        foreach (var (name, value) in EditsOf(control))
        {
            if (PropertyOfControl[layerType].TryGetValue(name, out var property) && property != $"{layerType}-color")
            {
                Paint(expected)[property] = value.StartsWith('#') ? value : double.Parse(value, CultureInfo.InvariantCulture);
            }
        }

        AssertEditIsSavedAs(expected, stored, control);
    }

    [Theory]
    [MemberData(nameof(ClassStyleEdits))]
    public void NoControlReplacesAStyleSetWhollyByTheData(string layerType, string classes, string control)
    {
        var stored = ClassStyle(layerType, classes);
        foreach (var property in PropertyOfControl[layerType].Values)
        {
            Paint(stored)[property] = JsonNode.Parse(property.EndsWith("color", StringComparison.Ordinal) ? classes : Interpolate);
        }

        AssertEditIsSavedAs(stored, stored, control);
    }

    [Theory]
    [InlineData("fill")]
    [InlineData("line")]
    [InlineData("circle")]
    public void AClassColorIsShownAsSetByTheData(string layerType)
    {
        var server = new SharedStyleServer { Stored = ClassStyle(layerType, Match) };
        using var context = SharedStyleEditor.Context(server);

        var page = SharedStyleEditor.Open(context, Style, SharedStyleEditor.MapLibreMode);

        var control = page.Find($"[{(layerType == "line" ? StrokeControl : FillControl)}]");
        Assert.True(control.HasAttribute("disabled"));
        Assert.Equal("Set by the data or zoom", control.GetAttribute("value"));
        Assert.Contains("leave values they cannot show unchanged", page.Find("[data-style-visual-kept]").TextContent, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(FillControl, "fill-color")]
    [InlineData(StrokeControl, "fill-outline-color")]
    [InlineData(OpacityControl, "fill-opacity")]
    [InlineData(WidthControl, null)]
    public void AControlAddsNoOtherPropertyToAStyleThatSetsFew(string control, string? added)
    {
        var stored = JsonNode.Parse("""{"version":8,"sources":{},"layers":[{"id":"parcels","type":"fill"}]}""")!.AsObject();
        var expected = stored.DeepClone().AsObject();
        if (added is not null)
        {
            var value = SharedStyleEditor.ValueFor(control);
            expected["layers"]![0]!["paint"] = new JsonObject { [added] = value.StartsWith('#') ? value : double.Parse(value, CultureInfo.InvariantCulture) };
        }

        AssertEditIsSavedAs(expected, stored, control);
    }

    [Theory]
    [InlineData(FillControl)]
    [InlineData(OpacityControl)]
    [InlineData("data-style-preset='ocean'")]
    public void TheControlsLeaveABackgroundBelowTheDataAlone(string control)
    {
        var stored = ClassStyle("fill", "\"#ff0000\"");
        var background = JsonNode.Parse("""{"id":"paper","type":"background","paint":{"background-color":"#fafafa"}}""")!;
        stored["layers"]!.AsArray().Insert(0, background.DeepClone());
        var server = new SharedStyleServer { Stored = stored };
        using var context = SharedStyleEditor.Context(server);
        var page = SharedStyleEditor.Open(context, Style, SharedStyleEditor.MapLibreMode);
        Assert.Contains("“parcels”", page.Find("[data-style-visual-layer]").TextContent, StringComparison.Ordinal);

        SharedStyleEditor.Use(page, control);

        var layers = SharedStyleEditor.Document(page)["layers"]!;
        SharedStyleEditor.AssertSameJson(background, layers[0]);
        Assert.False(JsonNode.DeepEquals(stored["layers"]![1], layers[1]));
    }

    [Theory]
    [InlineData("\"rgba(1,2,3,0.5)\"", "Not editable here")]
    [InlineData("\"rgb(1,2,300)\"", "Not editable here")]
    [InlineData("\"hsl(120,50%,50%)\"", "Not editable here")]
    [InlineData("\"red\"", "Not editable here")]
    [InlineData("null", "Not editable here")]
    [InlineData("7", "Not editable here")]
    [InlineData("""{"property":"zone","stops":[["R","#ff0000"]]}""", "Set by the data or zoom")]
    [InlineData("\"#2D69A5\"", "#2D69A5")]
    [InlineData("\"#abc\"", "#aabbcc")]
    [InlineData("\"rgba(1, 2, 3, 1)\"", "#010203")]
    [InlineData("\"rgb(1,2,3)\"", "#010203")]
    public void AColorIsShownOrLeftAlone(string color, string shown)
    {
        var stored = ClassStyle("fill", color);
        var server = new SharedStyleServer { Stored = stored };
        using var context = SharedStyleEditor.Context(server);
        var page = SharedStyleEditor.Open(context, Style, SharedStyleEditor.MapLibreMode);
        var control = page.Find($"[{FillControl}]");
        Assert.Equal(shown, control.GetAttribute("value"));
        Assert.Equal(!shown.StartsWith('#'), control.HasAttribute("disabled"));

        SharedStyleEditor.Use(page, OpacityControl);

        var expected = stored.DeepClone().AsObject();
        Paint(expected)["fill-opacity"] = 0.25;
        SharedStyleEditor.AssertSameJson(expected, SharedStyleEditor.Document(page));
    }

    [Theory]
    [InlineData(StrokeControl, "line-color", "#1A4D80")]
    [InlineData(WidthControl, "line-width", "0.75")]
    public void TheStrokeControlsOfAPolygonActOnItsOutlineLayer(string control, string property, string shown)
    {
        var server = new SharedStyleServer { Stored = PolygonWithOutline() };
        using var context = SharedStyleEditor.Context(server);
        var page = SharedStyleEditor.Open(context, Style, SharedStyleEditor.MapLibreMode);
        Assert.Equal(shown, page.Find($"[{control}]").GetAttribute("value"));
        Assert.Contains("its outline “layer-3-outline”", page.Find("[data-style-visual-layer]").TextContent, StringComparison.Ordinal);

        SharedStyleEditor.Use(page, control);

        var value = SharedStyleEditor.ValueFor(control);
        var expected = PolygonWithOutline();
        expected["layers"]![1]!["paint"]![property] = value.StartsWith('#') ? value : double.Parse(value, CultureInfo.InvariantCulture);
        SharedStyleEditor.AssertSameJson(expected, SharedStyleEditor.Document(page));
    }

    [Theory]
    [InlineData("""{"version":8,"layers":[{"id":"\ud83d","type":"fill"}]}""")]
    [InlineData("""{"version":8,"layers":[{"id":"a","type":"fill","paint":{"fill-color":"\ud83d"}}]}""")]
    [InlineData("""{"version":8,"\ud83d":1,"layers":[]}""")]
    [InlineData("""{"version":8,"name":"\ud83d","layers":[{"id":"a","type":"fill"}]}""")]
    [InlineData("""{"version":8,"layers":[],"layers":[]}""")]
    public void TextWithAPartThatCannotBeReadDoesNotBreakThePage(string typed)
    {
        var server = new SharedStyleServer { Stored = ClassStyle("fill", Match) };
        using var context = SharedStyleEditor.Context(server);
        var page = SharedStyleEditor.Open(context, Style, SharedStyleEditor.MapLibreMode);

        page.Find("[data-style-content]").Input(typed);
        Assert.Equal(typed, page.Find("[data-style-content]").GetAttribute("value"));
        SharedStyleEditor.Use(page, OpacityControl);

        Assert.Single(page.FindAll("[data-style-visual-controls]"));
        Assert.Contains("8", page.Find("[data-style-content]").GetAttribute("value"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("", "3.5")]
    [InlineData("-4", "0")]
    [InlineData("0.5625", "0.5625")]
    public void TheWidthFieldShowsWhatTheStyleHolds(string typed, string shown)
    {
        var server = new SharedStyleServer { Stored = ClassStyle("line", Match) };
        using var context = SharedStyleEditor.Context(server);
        var page = SharedStyleEditor.Open(context, Style, SharedStyleEditor.MapLibreMode);

        page.Find($"[{WidthControl}]").Change(typed);

        Assert.Equal(shown, page.Find($"[{WidthControl}]").GetAttribute("value"));
        Assert.Equal(double.Parse(shown, CultureInfo.InvariantCulture), (double)Paint(SharedStyleEditor.Document(page))["line-width"]!);
    }

    [Fact]
    public void AnotherStyleShowsNothingOfTheOneBefore()
    {
        var server = new SharedStyleServer { Stored = ClassStyle("fill", "\"#ff0000\"") };
        using var context = SharedStyleEditor.Context(server);
        var page = SharedStyleEditor.Open(context, "first", SharedStyleEditor.MapLibreMode);
        Assert.Equal("#ff0000", page.Find($"[{FillControl}]").GetAttribute("value"));
        Assert.Equal("0.55", page.Find($"[{OpacityControl}]").GetAttribute("value"));

        server.Stored = ClassStyle("fill", Match);
        Paint(server.Stored).Remove("fill-opacity");
        Paint(server.Stored).Remove("fill-outline-color");
        page.Render(parameters => parameters.Add(component => component.StyleId, "second"));

        page.WaitForAssertion(() => Assert.Equal("Set by the data or zoom", page.Find($"[{FillControl}]").GetAttribute("value")));
        Assert.Equal("#000000", page.Find($"[{StrokeControl}]").GetAttribute("value"));
        Assert.Equal("1", page.Find($"[{OpacityControl}]").GetAttribute("value"));
        Assert.Equal(2, page.FindAll("[data-style-control-note]").Count);
    }

    [Theory]
    [InlineData("fill", Match)]
    [InlineData("fill", Step)]
    [InlineData("line", Match)]
    [InlineData("line", Step)]
    [InlineData("circle", Match)]
    [InlineData("circle", Step)]
    public void AClassStyleEditedAsTextIsSentAsTyped(string layerType, string classes)
    {
        var server = new SharedStyleServer { Stored = ClassStyle(layerType, classes) };
        using var context = SharedStyleEditor.Context(server);
        var page = SharedStyleEditor.Open(context, Style, SharedStyleEditor.MapLibreMode);
        var typed = "  " + server.Stored.ToJsonString().Replace("0.55", "0.550", StringComparison.Ordinal).Replace(",", " ,\n", StringComparison.Ordinal);

        page.Find("[data-style-content]").Input(typed);
        page.Find("[data-style-save]").Click();

        page.WaitForAssertion(() => Assert.Equal(typed, Assert.Single(server.Writes)));
    }

    [Theory]
    [InlineData(FillControl)]
    [InlineData(StrokeControl)]
    [InlineData(OpacityControl)]
    [InlineData(WidthControl)]
    [InlineData("data-style-preset='ocean'")]
    public void NoControlReplacesTextThatIsNotAStyle(string control)
    {
        var server = new SharedStyleServer { Stored = ClassStyle("fill", Match) };
        using var context = SharedStyleEditor.Context(server);
        var page = SharedStyleEditor.Open(context, Style, SharedStyleEditor.MapLibreMode);
        const string Unfinished = """{"version":8,"layers":[""";
        page.Find("[data-style-content]").Input(Unfinished);

        SharedStyleEditor.Use(page, control);

        Assert.Equal(Unfinished, page.Find("[data-style-content]").GetAttribute("value"));
    }

    private static void AssertEditIsSavedAs(JsonObject expected, JsonObject stored, string control)
    {
        var server = new SharedStyleServer { Stored = stored.DeepClone().AsObject() };
        using var context = SharedStyleEditor.Context(server);
        var page = SharedStyleEditor.Open(context, Style, SharedStyleEditor.MapLibreMode);

        SharedStyleEditor.Use(page, control);
        page.Find("[data-style-save]").Click();

        page.WaitForAssertion(() => Assert.Single(server.Writes));
        SharedStyleEditor.AssertSameJson(expected, JsonNode.Parse(server.Writes[0]));
    }

    private static Dictionary<string, string> EditsOf(string control) =>
        control.StartsWith("data-style-preset", StringComparison.Ordinal)
            ? PresetValues[control.Split('\'')[1]]
            : new() { [control] = SharedStyleEditor.ValueFor(control) };

    private static Dictionary<string, string> PresetOf(params string[] values) =>
        Controls.Zip(values).ToDictionary(pair => pair.First, pair => pair.Second);

    private static JsonObject PolygonWithOutline() => JsonNode.Parse("""
        {
          "version": 8, "sources": {},
          "layers": [
            { "id": "layer-3-fill", "type": "fill", "source": "layer-3", "source-layer": "layer", "paint": { "fill-color": "#2D69A5", "fill-opacity": 0.4 } },
            { "id": "layer-3-outline", "type": "line", "source": "layer-3", "source-layer": "layer", "paint": { "line-color": "#1A4D80", "line-width": 0.75, "line-opacity": 0.8 } }
          ]
        }
        """)!.AsObject();

    private static JsonObject Paint(JsonObject style) => style["layers"]![0]!["paint"]!.AsObject();

    // Every object has a member that no control knows.
    private static JsonObject ClassStyle(string layerType, string color)
    {
        var paint = JsonNode.Parse(layerType switch
        {
            "fill" => """{"fill-outline-color":"#112233","fill-opacity":0.55}""",
            "line" => """{"line-width":3.5,"line-opacity":0.55,"line-dasharray":[4,2]}""",
            _ => """{"circle-radius":7,"circle-stroke-color":"#112233","circle-stroke-width":2.5,"circle-opacity":0.55}"""
        })!.AsObject();
        paint[$"{layerType}-color"] = JsonNode.Parse(color);
        paint["futurePaint"] = new JsonObject { ["nested"] = "kept" };
        var style = JsonNode.Parse("""
            {
              "version": 8, "name": "Flächen & Wege", "futureStyle": 1, "metadata": { "owner": "planning", "futureMetadata": true },
              "glyphs": "https://fonts.example/{fontstack}/{range}.pbf",
              "sources": { "layer-3": { "type": "vector", "tiles": ["https://honua.example/tiles/3/{z}/{x}/{y}.mvt"], "futureSource": 1 } },
              "layers": [
                { "id": "parcels", "type": "", "source": "layer-3", "source-layer": "layer", "minzoom": 9, "filter": ["has", "zone"], "layout": { "visibility": "visible", "futureLayout": 1 }, "futureLayer": 2 },
                { "id": "casing", "type": "line", "source": "layer-3", "source-layer": "layer", "paint": { "line-color": "#445566", "line-width": 6, "futurePaint": 2 }, "futureLayer": 3 },
                { "id": "labels", "type": "symbol", "source": "layer-3", "source-layer": "layer", "layout": { "text-field": ["get", "name"], "futureLayout": 2 }, "paint": { "text-color": "#000000", "futurePaint": 3 }, "futureLayer": 4 }
              ]
            }
            """)!.AsObject();
        style["layers"]![0]!["type"] = layerType;
        style["layers"]![0]!["paint"] = paint;
        return style;
    }
}
