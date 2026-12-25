using System.Text.Json.Nodes;
using Bunit;
using static Honua.Console.Shell.Tests.LayerStyleEditorHost;
using static Honua.Console.Shell.Tests.StoredDrawings;

namespace Honua.Console.Shell.Tests;

public sealed class LayerStyleClassLimitTests
{
    [Theory]
    [InlineData("minValue")]
    [InlineData("classMinValue")]
    [InlineData("minValue classMinValue")]
    public void ClearingTheFirstMinimumRemovesIt(string storedMembers)
    {
        var drawing = Drawing(ClassBreaks);
        SetMinimums(drawing, storedMembers, 1);
        using var editor = new LayerStyleEditorHost(drawing);

        editor.Page.Find("[data-style-break-min='0']").Change(string.Empty);

        AssertSameJson(Drawing(ClassBreaks), editor.Save());
    }

    [Theory]
    [InlineData("break-min-0")]
    [InlineData("break-max-1")]
    public void ANumberFieldTheBrowserRejectsBlocksTheSaveUntilItIsCorrected(string field)
    {
        using var editor = new LayerStyleEditorHost(Drawing(ClassBreaks));
        editor.AnswerNumberCheck(field);
        editor.Page.Find("[data-style-transparency]").Change("40");

        editor.Page.Find("[data-layer-style-save]").Click();

        Assert.Empty(editor.Edits);
        Assert.Contains("Nothing was saved.", editor.Page.Find("[data-layer-style-number-error]").TextContent, StringComparison.Ordinal);
        Assert.Equal(field, Assert.Single(editor.Page.FindAll("[data-number-input-error]")).GetAttribute("data-number-input-error"));
        Assert.Equal("true", editor.Page.Find($"[data-number-input='{field}']").GetAttribute("aria-invalid"));

        editor.Page.Find($"[data-number-input='{field}']").Input(string.Empty);
        Assert.Empty(editor.Page.FindAll("[data-number-input-error], [data-layer-style-number-error]"));
        editor.AnswerNumberCheck();
        AssertSameJson(With(Drawing(ClassBreaks), drawing => drawing["transparency"] = 40), editor.Save());
    }

    [Fact]
    public void InvalidTextKeepsTheStoredMinimumWhileTheRendererTypeChanges()
    {
        var stored = With(Drawing(ClassBreaks), drawing => SetMinimums(drawing, "minValue", 5));
        using var editor = new LayerStyleEditorHost(stored);
        editor.ReportInvalidText();

        editor.Page.Find("[data-style-break-min='0']").Change(string.Empty);
        editor.SelectRenderer("simple");
        editor.SelectRenderer("classBreaks");

        Assert.Equal("5", editor.Page.Find("[data-style-break-min='0']").GetAttribute("value"));
        AssertSameJson(stored, editor.Save());
    }

    [Fact]
    public void AMinimumIsRemovedWhenTheScriptIsLoadedAgainForTheField()
    {
        using var editor = OpenWithMinimumWithoutScript();
        editor.RepairScriptLoads();

        editor.Page.Find("[data-style-break-min='0']").Change(string.Empty);

        AssertSameJson(Drawing(ClassBreaks), editor.ShownDrawing);
        AssertSameJson(Drawing(ClassBreaks), editor.Save());
    }

    [Fact]
    public void AClearedMinimumBlocksTheSaveUntilTheScriptIsLoaded()
    {
        using var editor = OpenWithMinimumWithoutScript();
        editor.Page.Find("[data-style-break-min='0']").Change(string.Empty);

        editor.Page.Find("[data-layer-style-save]").Click();

        Assert.Empty(editor.Edits);
        Assert.Contains("could not be checked", editor.Page.Find("[data-layer-style-number-error]").TextContent, StringComparison.Ordinal);
        editor.RepairScriptLoads();
        AssertSameJson(Drawing(ClassBreaks), editor.Save());
    }

    [Fact]
    public void ATextRemovedWithoutAChangeEventRemovesTheMinimum()
    {
        using var editor = new LayerStyleEditorHost(With(Drawing(ClassBreaks), drawing => SetMinimums(drawing, "minValue", 5)));

        editor.Page.Find("[data-style-break-min='0']").Input(string.Empty);
        editor.Page.Find("[data-style-break-min='0']").Blur();

        AssertSameJson(Drawing(ClassBreaks), editor.Save());
    }

    [Fact]
    public void ADrawingWrittenAsTextReplacesTheMarkedFields()
    {
        using var editor = new LayerStyleEditorHost(Drawing(ClassBreaks));
        BlockSaveOnFirstMinimum(editor);

        editor.Page.Find("[data-layer-style-drawing]").Change(With(Drawing(ClassBreaks), drawing => SetMinimums(drawing, "minValue", 5)).ToJsonString());

        Assert.Equal("5", editor.Page.Find("[data-style-break-min='0']").GetAttribute("value"));
        AssertNothingIsMarked(editor);
    }

    [Fact]
    public void ARendererThatIsShownAgainReplacesTheMarkedFields()
    {
        using var editor = new LayerStyleEditorHost(Drawing(ClassBreaks));
        editor.SelectRenderer("simple");
        editor.SelectRenderer("classBreaks");
        BlockSaveOnFirstMinimum(editor);

        editor.SelectRenderer("simple");

        AssertNothingIsMarked(editor);
    }

    [Fact]
    public void AnotherGeometryTypeReplacesTheMarkedFields()
    {
        using var editor = new LayerStyleEditorHost(Drawing(ClassBreaks));
        BlockSaveOnFirstMinimum(editor);

        editor.Page.Render(parameters => parameters.Add(panel => panel.GeometryType, "Point"));

        AssertNothingIsMarked(editor);
    }

    [Fact]
    public void ANumberFieldTheBrowserRejectsBlocksTheSaveWhenNothingElseChanged()
    {
        using var editor = new LayerStyleEditorHost(Drawing(ClassBreaks));
        editor.AnswerNumberCheck("break-min-0");

        editor.Page.Find("[data-layer-style-save]").Click();

        Assert.Single(editor.Page.FindAll("[data-number-input-error]"));
        Assert.Empty(editor.Page.FindAll("[data-layer-style-unchanged]"));
    }

    [Fact]
    public void AMinimumClearedRightBeforeTheSaveIsRemoved()
    {
        var drawing = Drawing(ClassBreaks);
        SetMinimums(drawing, "minValue", 1);
        using var editor = new LayerStyleEditorHost(drawing);
        editor.DelayNumberCheck();

        editor.Page.Find("[data-style-break-min='0']").Change(string.Empty);
        editor.Page.Find("[data-layer-style-save]").Click();

        Assert.True(editor.Page.Find("[data-layer-style-save]").HasAttribute("disabled"));
        Assert.Empty(editor.Edits);
        editor.AnswerNumberCheck();
        editor.Page.WaitForAssertion(() => Assert.Single(editor.Edits));
        AssertSameJson(Drawing(ClassBreaks), JsonNode.Parse(editor.Edits[0].DrawingInfoJson!));
    }

    [Fact]
    public void NumbersThatCannotBeCheckedAreNotSaved()
    {
        using var editor = new LayerStyleEditorHost(Drawing(ClassBreaks));
        editor.FailNumberCheck();
        editor.Page.Find("[data-style-transparency]").Change("40");

        editor.Page.Find("[data-layer-style-save]").Click();

        Assert.Contains("could not be checked", editor.Page.Find("[data-layer-style-number-error]").TextContent, StringComparison.Ordinal);
        Assert.Empty(editor.Edits);
    }

    [Fact]
    public void AnEmptiedMaximumKeepsItsValueAndIsRequired()
    {
        using var editor = new LayerStyleEditorHost(Drawing(ClassBreaks));
        var maximum = editor.Page.Find("[data-style-break-max='0']");

        maximum.Change(string.Empty);

        Assert.True(maximum.HasAttribute("required"));
        AssertSameJson(Drawing(ClassBreaks), editor.Save());
    }

    [Fact]
    public void AMinimumThatChangesElsewhereIsShown()
    {
        using var editor = new LayerStyleEditorHost(Drawing(ClassBreaks));
        editor.Page.Find("[data-style-break-min='0']").Change("5");

        editor.Page.Find("[data-style-remove-break='0']").Click();

        Assert.Equal("100.125", editor.Page.Find("[data-style-break-min='0']").GetAttribute("value"));
    }

    [Fact]
    public void AClearedLabelNamesTheRangeTheClassCovers()
    {
        using var editor = new LayerStyleEditorHost(Drawing(ClassBreaks));

        editor.Page.Find("[data-style-break-row='1'] input[type=text]").Change(string.Empty);

        Assert.Equal("100.125 – 200", (string?)editor.Save()["renderer"]!["classBreakInfos"]![1]!["label"]);
    }

    [Theory]
    [InlineData("", "minValue")]
    [InlineData("minValue", "minValue")]
    [InlineData("classMinValue", "classMinValue")]
    [InlineData("minValue classMinValue", "minValue classMinValue")]
    public void TheFirstMinimumIsWrittenWhereItIsStored(string storedMembers, string savedMembers)
    {
        var drawing = Drawing(ClassBreaks);
        SetMinimums(drawing, storedMembers, 1);
        using var editor = new LayerStyleEditorHost(drawing);

        editor.Page.Find("[data-style-break-min='0']").Change("3");

        AssertSameJson(With(drawing, expected => SetMinimums(expected, savedMembers, 3)), editor.Save());
    }

    [Fact]
    public void RemovingAClassKeepsTheRangeOfTheNextOne()
    {
        var stored = Drawing(ClassBreaks);
        using var editor = new LayerStyleEditorHost(stored);

        editor.Page.Find("[data-style-remove-break='0']").Click();

        AssertSameJson(
            With(stored, drawing =>
            {
                var classes = drawing["renderer"]!["classBreakInfos"]!.AsArray();
                classes.RemoveAt(0);
                classes[0]!["classMinValue"] = 100.125;
            }),
            editor.Save());
    }

    private static LayerStyleEditorHost OpenWithMinimumWithoutScript()
    {
        var editor = new LayerStyleEditorHost(With(Drawing(ClassBreaks), drawing => SetMinimums(drawing, "minValue", 5)));
        editor.FailScriptLoads();
        Assert.Equal("5", editor.Page.Find("[data-style-break-min='0']").GetAttribute("value"));
        return editor;
    }

    private static void BlockSaveOnFirstMinimum(LayerStyleEditorHost editor)
    {
        editor.AnswerNumberCheck("break-min-0");
        editor.Page.Find("[data-layer-style-save]").Click();
        Assert.Single(editor.Page.FindAll("[data-number-input-error]"));
    }

    private static void AssertNothingIsMarked(LayerStyleEditorHost editor) =>
        Assert.Empty(editor.Page.FindAll("[data-number-input-error], [data-layer-style-number-error]"));

    private static void SetMinimums(JsonObject drawing, string members, double minimum)
    {
        var renderer = drawing["renderer"]!.AsObject();
        var firstClass = renderer["classBreakInfos"]![0]!.AsObject();
        foreach (var member in members.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            (member == "minValue" ? renderer : firstClass)[member] = minimum;
        }
    }
}
