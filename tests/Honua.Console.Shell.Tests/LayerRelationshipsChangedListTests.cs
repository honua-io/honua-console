using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.Shell.Tests;

public sealed class LayerRelationshipsChangedListTests
{
    private static readonly ConsoleLayerRelationship Owners = StoredRelationships.Owners;
    private static readonly ConsoleLayerRelationship Permits = StoredRelationships.Permits;

    [Fact]
    public void ARowAddedElsewhereIsShownBeforeTheListIsSent()
    {
        using var page = new RelationshipsPage();
        page.Rename("renamed");
        page.Server.Stored = [Owners, Permits];

        page.Save();

        Assert.Empty(page.Server.Saved);
        Assert.Equal("Nothing was saved, because the stored list had changed.", page.NotSaved);
        Assert.Contains("Check the list before you save it", page.ListChange, StringComparison.Ordinal);
        Assert.Equal("New in the stored list.", page.RowChange);
        Assert.Equal(["renamed", "permits"], page.Names);

        page.Save();

        Assert.Equal([Owners with { Name = "renamed" }, Permits], Assert.Single(page.Server.Saved));
        Assert.Empty(page.Panel.FindAll("[data-relationships-list-changed], [data-rel-changed-elsewhere]"));
    }

    [Fact]
    public void AChangeBetweenTwoSavesIsNotOverwritten()
    {
        using var page = new RelationshipsPage();
        page.Rename("first");
        page.Save();
        page.Server.Stored = [.. page.Server.Stored, Permits];

        page.Rename("second");
        page.Save();

        Assert.Single(page.Server.Saved);
        Assert.Equal(["second", "permits"], page.Names);
    }

    [Fact]
    public void AMemberThatThePageDoesNotShowIsTakenOver()
    {
        using var page = new RelationshipsPage();
        page.Rename("renamed");
        page.Server.Stored = [Owners with { Description = "Changed", Composite = true }];

        page.Save();
        Assert.Empty(page.Server.Saved);
        Assert.Equal("Changed in the stored list.", page.RowChange);
        page.Save();

        Assert.Equal([Owners with { Name = "renamed", Description = "Changed", Composite = true }], Assert.Single(page.Server.Saved));
    }

    [Fact]
    public void ARowRemovedElsewhereIsNamedAndNotSentAgain()
    {
        using var page = new RelationshipsPage(Owners, Permits);
        page.Rename("renamed");
        page.Server.Stored = [Owners];

        page.Save();
        Assert.Contains("No longer stored: permits.", page.ListChange, StringComparison.Ordinal);
        page.Save();

        Assert.Equal([Owners with { Name = "renamed" }], Assert.Single(page.Server.Saved));
    }

    [Fact]
    public void AnEditOnARowRemovedElsewhereStaysVisible()
    {
        using var page = new RelationshipsPage();
        page.Rename("renamed");
        page.Server.Stored = [];

        page.Save();

        Assert.Empty(page.Server.Saved);
        Assert.Equal(["renamed"], page.Names);
        Assert.Equal("No longer in the stored list. This edited row is part of the next save.", page.RowChange);
    }

    [Fact]
    public void ARowRemovedHereAndChangedElsewhereIsNamed()
    {
        using var page = new RelationshipsPage();
        page.Panel.Find("[data-rel-remove]").Click();
        page.Server.Stored = [Owners with { Name = "holders" }];

        page.Save();

        Assert.Empty(page.Server.Saved);
        Assert.Contains("Removed here, but changed in the stored list: holders.", page.ListChange, StringComparison.Ordinal);
    }

    [Fact]
    public void WithoutAReadBeforeTheSaveNothingIsSent()
    {
        using var page = new RelationshipsPage();
        page.Rename("renamed");
        page.Server.FailsReads = true;

        page.Save();

        Assert.Empty(page.Server.Saved);
        Assert.Contains("could not be read before the save", page.NotSaved, StringComparison.Ordinal);
        Assert.Equal(["renamed"], page.Names);
    }

    [Fact]
    public void ARefusedSaveKeepsTheEntriesAsUnsaved()
    {
        using var page = new RelationshipsPage();
        page.Server.Refusal = new() { State = "Rejected", Detail = "Unknown origin field." };
        page.Rename("renamed");

        page.Save();

        Assert.Contains("Unknown origin field.", page.Result, StringComparison.Ordinal);
        Assert.Equal(["renamed"], page.Names);
        Assert.Equal(1, page.UnsavedCount);
        Assert.Empty(page.Panel.FindAll("[data-relationships-list-changed]"));
    }

    [Fact]
    public void ALostAnswerForAListThatWasNotStoredCanBeSentAgain()
    {
        using var page = new RelationshipsPage();
        page.Server.LosesAnswers = page.Server.StoresNothing = true;
        page.Rename("renamed");
        page.Save();
        Assert.Equal(1, page.UnsavedCount);
        Assert.Empty(page.Panel.FindAll("[data-relationships-list-changed]"));

        page.Server.LosesAnswers = page.Server.StoresNothing = false;
        page.Save();

        Assert.Equal(2, page.Server.Saved.Count);
        Assert.Equal(0, page.UnsavedCount);
    }

    [Fact]
    public void ASaveKeepsTheControlsOfTheRow()
    {
        using var page = new RelationshipsPage();
        page.Panel.Find("[data-rel-related]").Change("__custom__");
        page.Rename("renamed");

        page.Save();

        Assert.NotNull(page.Panel.Find("[data-rel-related-custom]"));
    }

    [Fact]
    public void AnEmptiedListThatWasNotReadAgainIsNotCalledUnauthored()
    {
        using var page = new RelationshipsPage();
        page.Panel.Find("[data-rel-remove]").Click();
        page.Server.LosesReadsAfterSave = true;

        page.Save();

        Assert.Single(page.Server.Saved);
        Assert.Contains("has not been read since the last save", page.Panel.Find("[data-relationships-empty]").TextContent, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(502)]
    [InlineData(504)]
    public void AGatewayErrorLeavesTheOutcomeOpen(int status)
    {
        var issue = new HonuaAdminEndpointIssue("Unavailable", "relationships", "The gateway did not answer.", status);

        Assert.Equal(ConsoleWriteOutcome.UnverifiedState, issue.AsWriteOutcome().State);
    }
}
