using System.Text.Json.Nodes;
using static Honua.Console.IntegrationTests.SharedStyleEditor;

namespace Honua.Console.IntegrationTests;

public sealed class SharedStyleRendererControlTests
{
    public static TheoryData<string, string> RendererEditsThatLoseData()
    {
        var edits = new TheoryData<string, string>();
        foreach (var renderer in new[]
        {
            """{"type":"uniqueValue","field1":"zone","defaultSymbol":null,"uniqueValueInfos":[{"value":"R","label":"Homes","symbol":{"type":"esriSFS","color":[255,0,0,255],"outline":null,"futureSetting":1}}],"futureSetting":2}""",
            """{"type":"classBreaks","field":"area","minValue":0,"classBreakInfos":[{"classMaxValue":10,"symbol":{"type":"esriSLS","color":[255,0,0,255],"width":3}}]}""",
            """{"type":"simple","symbol":{"type":"esriPMS","url":"pin.png","imageData":"AA==","width":12,"height":12}}""",
            """{"type":"simple","symbol":{"type":"CIMSymbolReference","symbol":{"type":"CIMPointSymbol"}}}""",
            """{"type":"simple"}"""
        })
        {
            foreach (var control in Controls.Concat(Presets))
            {
                edits.Add(renderer, control);
            }
        }

        return edits;
    }

    [Theory]
    [MemberData(nameof(RendererEditsThatLoseData))]
    public void NoControlRewritesARendererItDoesNotKnow(string renderer, string control)
    {
        var drawing = new JsonObject { ["renderer"] = JsonNode.Parse(renderer), ["transparency"] = 20 };

        AssertRendererEdit(drawing, drawing, control);
    }

    [Theory]
    [InlineData("esriSFS", FillControl, "color=[171,205,239,200]")]
    [InlineData("esriSFS", OpacityControl, "color=[1,2,3,64]")]
    [InlineData("esriSFS", StrokeControl, "outline/color=[171,205,239,90]")]
    [InlineData("esriSFS", WidthControl, "outline/width=4.5")]
    [InlineData("esriSMS", FillControl, "color=[171,205,239,200]")]
    [InlineData("esriSMS", WidthControl, "outline/width=4.5")]
    [InlineData("esriSLS", FillControl, null)]
    [InlineData("esriSLS", StrokeControl, "color=[171,205,239,200]")]
    [InlineData("esriSLS", OpacityControl, "color=[1,2,3,64]")]
    [InlineData("esriSLS", WidthControl, null)]
    public void AControlOnAPlainRendererChangesOnlyItsOwnPart(string symbolType, string control, string? change)
    {
        var symbol = JsonNode.Parse($$"""{"type":"{{symbolType}}","style":"kept","color":[1,2,3,200],"futureSetting":1}""")!.AsObject();
        if (symbolType == "esriSLS")
        {
            symbol["width"] = 1.5;
        }
        else
        {
            symbol["outline"] = JsonNode.Parse("""{"type":"esriSLS","style":"esriSLSDash","color":[4,5,6,90],"width":0.75,"futureSetting":2}""");
        }

        var drawing = new JsonObject { ["renderer"] = new JsonObject { ["type"] = "simple", ["label"] = "Häuser", ["symbol"] = symbol }, ["futureSetting"] = 3 };
        var expected = drawing.DeepClone().AsObject();
        if (change?.Split('=') is [var path, var value])
        {
            var steps = path.Split('/');
            var owner = steps[..^1].Aggregate(expected["renderer"]!["symbol"]!, (node, step) => node[step]!);
            owner[steps[^1]] = JsonNode.Parse(value);
        }

        AssertRendererEdit(expected, drawing, control);
    }

    private static void AssertRendererEdit(JsonObject expected, JsonObject drawing, string control)
    {
        var server = new SharedStyleServer { Stored = [], Renderer = drawing.ToJsonString() };
        using var context = SharedStyleEditor.Context(server);
        var page = SharedStyleEditor.Open(context, "shared", SharedStyleEditor.RendererMode);

        SharedStyleEditor.Use(page, control);

        SharedStyleEditor.AssertSameJson(expected, SharedStyleEditor.Document(page));
    }
}
