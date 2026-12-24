using System.Text.Json.Nodes;
using Bunit;
using Honua.Console.Shell.Pages;

namespace Honua.Console.IntegrationTests;

public sealed class SharedStyleNextEditTests
{
    private const string Style = "shared";
    private const string PlainFill = """{"type":"simple","symbol":{"type":"esriSFS","style":"esriSFSSolid","color":[1,2,3,255],"outline":{"type":"esriSLS","style":"esriSLSSolid","color":[4,5,6,255],"width":0.75}}}""";
    private const string PlainLine = """{"type":"simple","symbol":{"type":"esriSLS","style":"esriSLSSolid","color":[1,2,3,255],"width":1.5}}""";
    private const string PlainMarker = """{"type":"simple","symbol":{"type":"esriSMS","style":"esriSMSCircle","color":[1,2,3,255],"size":6,"outline":{"type":"esriSLS","style":"esriSLSSolid","color":[4,5,6,255],"width":0.75}}}""";

    [Theory]
    [InlineData("""{"renderer":{"type":"uniqueValue","field1":"zone","uniqueValueInfos":[]}}""", "by attribute value")]
    [InlineData("""{"renderer":{"type":"classBreaks","field":"area","classBreakInfos":[]}}""", "by attribute value")]
    [InlineData("""{"renderer":{"type":"simple","symbol":{"type":"esriPMS","url":"pin.png"}}}""", "a symbol other than a plain marker")]
    [InlineData("""{"renderer":{"type":"simple","symbol":{"type":"esriSLS","color":[1,2,3,255],"width":3}}}""", "the line width 3")]
    [InlineData("""{"renderer":{"type":"simple","symbol":{"type":"esriSLS","color":[1,2,3,255],"width":"3"}}}""", "the line width 3")]
    [InlineData("""{"renderer":{"type":"simple","symbol":{"type":"esriSMS","color":[1,2,3,255],"size":-2}}}""", "“size”")]
    [InlineData("""{"renderer":{"type":"simple","symbol":{"type":"esriSMS","color":[1,2,3,255],"size":"-2"}}}""", "“size”")]
    [InlineData("""{"renderer":{"type":"simple","symbol":{"type":"esriSFS","style":"esriSFSSolid","color":[1,2,3,0]}}}""", "a fill that is invisible")]
    [InlineData("""{"renderer":{"type":"simple","symbol":{"type":"esriSFS","style":"esriSFSNull","color":[1,2,3,255]}}}""", "a fill that is invisible")]
    [InlineData("""{"renderer":{"type":"simple","symbol":{"type":"esriSFS","color":[1,2,3,255]}},"transparency":100}""", "a fill that is invisible")]
    [InlineData("""{"renderer":{"type":"simple","symbol":{"type":"\ud83d"}}}""", "half of an escaped character pair")]
    [InlineData("""{"renderer":{"type":"simple","symbol":{"type":"esriSFS","color":[1,2,3,255],"outline":{"color":[1,2,3,255],"width":-1}}}}""", "“width” of the outline")]
    [InlineData("""{"renderer":{"type":"simple","field1":"zone","label":"All","symbol":{"type":"esriSFS","color":[1,2,3,255]}}}""", "“field1” of the renderer")]
    [InlineData("""{"renderer":{"type":"simple","symbol":{"type":"esriSFS","color":[1,2,3,255]}},"labelingInfo":[{"labelExpression":"[name]"}]}""", "the map labels")]
    public void RendererModeRefusesToSaveWhatItCouldNotEditAgain(string submitted, string named)
    {
        var server = SharedStyleServer.Storing(PlainRenderer(PlainFill));
        server.StoresRenderers = false;
        using var context = SharedStyleEditor.Context(server);
        var page = SharedStyleEditor.Open(context, Style, SharedStyleEditor.RendererMode);
        page.Find("[data-style-content]").Input(submitted);

        page.Find("[data-style-save]").Click();

        Assert.Empty(server.Writes);
        page.WaitForAssertion(() => Assert.Contains(named, page.Find("[data-style-save-losses]").TextContent, StringComparison.Ordinal));
        Assert.Contains("could not edit it again", page.Find("[data-style-save-block]").TextContent, StringComparison.Ordinal);
        Assert.Contains("MapLibre JSON", page.Find("[data-style-save-block]").TextContent, StringComparison.Ordinal);
        Assert.Equal(submitted, page.Find("[data-style-content]").GetAttribute("value"));
    }

    [Theory]
    [InlineData("[1,2,3,0]", 0)]
    [InlineData("[0,0,0,0]", 1)]
    public void ASaveNeverErasesTheColorOfAnInvisibleFill(string color, int writes)
    {
        var server = SharedStyleServer.Storing(PlainRenderer(PlainFill.Replace("[1,2,3,255]", color, StringComparison.Ordinal).Replace("esriSFSSolid", "esriSFSNull", StringComparison.Ordinal)));
        server.StoresRenderers = false;
        using var context = SharedStyleEditor.Context(server);
        var page = SharedStyleEditor.Open(context, Style, SharedStyleEditor.RendererMode);
        Assert.Equal("Not editable here", page.Find("[data-style-visual-fill]").GetAttribute("value"));
        Assert.Equal("Not editable here", page.Find("[data-style-visual-opacity]").GetAttribute("value"));

        SharedStyleEditor.Use(page, "data-style-visual-width");
        page.Find("[data-style-save]").Click();

        page.WaitForAssertion(() => Assert.Equal(1 - writes, page.FindAll("[data-style-save-block]").Count));
        Assert.Equal(writes, server.Writes.Count);
    }

    [Theory]
    [InlineData("amber")]
    [InlineData("slate")]
    [InlineData("ocean")]
    public void APresetOnAPlainLineCanBeSaved(string preset)
    {
        var server = SharedStyleServer.Storing(PlainRenderer(PlainLine));
        using var context = SharedStyleEditor.Context(server);
        var page = SharedStyleEditor.Open(context, Style, SharedStyleEditor.RendererMode);

        SharedStyleEditor.Use(page, $"data-style-preset='{preset}'");

        Save(page, server, 1);
        Assert.Contains("\"width\": 1.5", server.Writes[0], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(PlainFill, "data-style-visual-width")]
    [InlineData(PlainFill, "data-style-visual-fill")]
    [InlineData(PlainLine, "data-style-visual-stroke")]
    [InlineData(PlainLine, "data-style-visual-opacity")]
    [InlineData(PlainMarker, "data-style-visual-width")]
    [InlineData(PlainMarker, "data-style-visual-opacity")]
    public void APlainStyleCanBeSavedReloadedAndSavedAgain(string renderer, string control)
    {
        var server = SharedStyleServer.Storing(PlainRenderer(renderer));
        using var context = SharedStyleEditor.Context(server);
        var page = SharedStyleEditor.Open(context, Style, SharedStyleEditor.RendererMode);

        SharedStyleEditor.Use(page, control);
        Save(page, server, 1);
        page.Find("[data-style-reload]").Click();
        page.WaitForAssertion(() => Assert.False(page.Find("[data-style-save]").HasAttribute("disabled")));
        SharedStyleEditor.Use(page, renderer == PlainLine ? "data-style-visual-stroke" : "data-style-visual-fill");
        Save(page, server, 2);

        Assert.False(JsonNode.DeepEquals(PlainRenderer(renderer), JsonNode.Parse(server.Writes[0])));
        Assert.Contains("171", server.Writes[1], StringComparison.Ordinal);
    }

    [Fact]
    public void ALineIsSavedOnceItsWidthIsSetBack()
    {
        var server = SharedStyleServer.Storing(PlainRenderer(PlainLine));
        using var context = SharedStyleEditor.Context(server);
        var page = SharedStyleEditor.Open(context, Style, SharedStyleEditor.RendererMode);
        SetWidth(page, "3");
        page.Find("[data-style-save]").Click();
        page.WaitForAssertion(() => Assert.Single(page.FindAll("[data-style-save-block]")));
        Assert.Empty(server.Writes);

        SetWidth(page, "\"1.5\"");
        Save(page, server, 1);
        SharedStyleEditor.Use(page, "data-style-visual-stroke");
        Save(page, server, 2);
    }

    private static void SetWidth(IRenderedComponent<StudioStyleEditorPage> page, string width)
    {
        var document = SharedStyleEditor.Document(page);
        document["renderer"]!["symbol"]!["width"] = JsonNode.Parse(width);
        page.Find("[data-style-content]").Input(document.ToJsonString());
    }

    private static void Save(IRenderedComponent<StudioStyleEditorPage> page, SharedStyleServer server, int writes)
    {
        page.Find("[data-style-save]").Click();
        page.WaitForAssertion(() =>
        {
            Assert.Empty(page.FindAll("[data-style-save-block]"));
            Assert.Equal(writes, server.Writes.Count);
            Assert.False(page.Find("[data-style-save]").HasAttribute("disabled"));
            Assert.Equal("false", page.Find("[data-shared-style-editor]").GetAttribute("data-style-dirty"));
        });
    }

    private static JsonObject PlainRenderer(string renderer) => new() { ["renderer"] = JsonNode.Parse(renderer) };
}
