using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Tests;

public sealed class VersionConflictSidesTests
{
    private const string Hana = """{ "name": "Hana", "area": 12.50, "note": null }""";
    private const string HanaBay = """{ "name": "Hana Bay", "area": 12.50, "note": "" }""";

    [Fact]
    public void AConflictWithADeletedRecordShowsTheValuesOfTheOtherSides()
    {
        using var context = new BunitContext();

        var diff = Render(context, new() { ConflictType = "updateDelete", BaseAttributes = Hana, VersionAttributes = HanaBay });

        Assert.Equal(["Record", "Present", "Deleted", "Present"], Cells(diff, "[data-record-presence]"));
        Assert.Equal(["name", "Hana", "—", "Hana Bay"], Cells(diff, "[data-field=name]"));
        Assert.Equal(["area", "12.50", "—", "12.50"], Cells(diff, "[data-field=area]"));
        Assert.Equal(["note", "∅", "—", "(empty text)"], Cells(diff, "[data-field=note]"));
    }

    [Fact]
    public void ARecordDeletedInTheVersionIsNamed()
    {
        using var context = new BunitContext();

        var diff = Render(context, new() { ConflictType = "deleteUpdate", BaseAttributes = Hana, DefaultAttributes = HanaBay });

        Assert.Equal(["Record", "Present", "Present", "Deleted"], Cells(diff, "[data-record-presence]"));
    }

    [Fact]
    public void ADuplicateInsertWithBaseValuesShowsThem()
    {
        using var context = new BunitContext();

        var diff = Render(context, new() { ConflictType = "duplicateInsert", BaseAttributes = Hana, DefaultAttributes = HanaBay, VersionAttributes = Hana });

        Assert.Equal(["name", "Hana", "Hana Bay", "Hana"], Cells(diff, "[data-field=name]"));
        Assert.Empty(diff.FindAll("[data-record-presence]"));
        Assert.Single(diff.FindAll("[data-choice-base]"));
    }

    [Fact]
    public void ADuplicateInsertWithoutBaseDoesNotOfferIt()
    {
        using var context = new BunitContext();

        var diff = Render(context, new() { ConflictType = "duplicateInsert", DefaultAttributes = Hana, VersionAttributes = HanaBay });

        Assert.Equal(["Record", "The server sent no base record", "Present", "Present"], Cells(diff, "[data-record-presence]"));
        Assert.Equal(["name", "—", "Hana", "Hana Bay"], Cells(diff, "[data-field=name]"));
        Assert.Empty(diff.FindAll("[data-choice-base]"));
    }

    [Theory]
    [InlineData("attribute")]
    [InlineData("deleteUpdate")]
    public void ADefaultSideThatWasNotSentIsNotShownAsAChange(string type)
    {
        using var context = new BunitContext();

        var diff = Render(context, new() { ConflictType = type, BaseAttributes = Hana, VersionAttributes = Hana, BaseGeometry = "POINT(0 0)", VersionGeometry = "POINT(0 0)" });

        Assert.Equal(["Record", "Present", "Not sent", "Present"], Cells(diff, "[data-record-presence]"));
        Assert.Equal(["note", "∅", "Not sent", "∅"], Cells(diff, "[data-field=note]"));
        Assert.Equal(["geometry (WKT)", "POINT(0 0)", "Not sent", "POINT(0 0)"], Cells(diff, "[data-field=geometry]"));
        Assert.Empty(diff.FindAll(".version-conflict-changed, .version-conflict-diff-cell"));
    }

    [Fact]
    public void AVersionSideThatWasNotSentIsNotCalledPresent()
    {
        using var context = new BunitContext();

        var diff = Render(context, new() { ConflictType = "updateDelete", BaseAttributes = Hana });

        Assert.Equal(["Record", "Present", "Deleted", "Not sent"], Cells(diff, "[data-record-presence]"));
    }

    [Fact]
    public void ABaseThatWasNotSentIsNamedBesideTheChoice()
    {
        using var context = new BunitContext();

        var diff = Render(context, new() { ConflictType = "attribute", DefaultAttributes = Hana, VersionAttributes = HanaBay });

        Assert.Single(diff.FindAll("[data-choice-base]"));
        Assert.Equal("The server did not send the base values.", diff.Find("[data-base-not-sent]").TextContent);
        Assert.Empty(diff.FindAll(".version-conflict-diff-cell"));
    }

    [Fact]
    public void AConflictWithoutValuesSaysSo()
    {
        using var context = new BunitContext();

        Assert.NotNull(Render(context, new() { ConflictType = "attribute" }).Find("[data-conflict-without-values]"));
    }

    private static IRenderedComponent<VersionConflictDiff> Render(BunitContext context, HonuaVersionConflict conflict) =>
        context.Render<VersionConflictDiff>(parameters => parameters.Add(component => component.Conflict, VersionConflictDiffBuilder.Build(conflict)));

    private static string[] Cells(IRenderedComponent<VersionConflictDiff> diff, string row) =>
        diff.Find(row).Children.Select(cell => cell.TextContent.Trim()).ToArray();
}
