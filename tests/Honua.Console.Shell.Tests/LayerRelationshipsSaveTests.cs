using Bunit;
using Honua.Console.Shell.Services;

namespace Honua.Console.Shell.Tests;

public sealed class LayerRelationshipsSaveTests
{
    [Fact]
    public void ANumberThatIsNotValidBlocksTheSave()
    {
        using var page = new RelationshipsPage();
        page.Panel.Find("[data-rel-name]").Change("renamed");
        page.Browser.ReportInvalidText(page.Panel.Find("[data-rel-esri]").GetAttribute("data-number-input")!);
        page.Panel.Find("[data-rel-esri]").Input("");

        page.Save();

        Assert.Contains("nothing was saved", page.NotSaved, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(page.Server.Saved);
    }

    [Theory]
    [InlineData("1.5")]
    [InlineData("3000000000")]
    public void ALayerIdThatIsNotAWholeNumberInRangeBlocksTheSave(string id)
    {
        using var page = new RelationshipsPage();
        page.Panel.Find("[data-rel-related]").Change("__custom__");
        page.Panel.Find("[data-rel-related-custom]").Change(id);

        page.Save();

        Assert.Equal("Nothing was saved. Correct the marked number fields.", page.NotSaved);
        Assert.Equal("Enter a whole number from -2147483648 to 2147483647, or empty the field.", page.Panel.Find("[data-number-input-error]").TextContent);
        Assert.Empty(page.Server.Saved);
    }

    [Fact]
    public void AnEmptiedRelationshipIdIsSentAsEmpty()
    {
        using var page = new RelationshipsPage();
        page.Panel.Find("[data-rel-esri]").Change("");

        page.Save();

        Assert.Null(Assert.Single(Assert.Single(page.Server.Saved)).EsriRelationshipId);
    }

    [Fact]
    public void WithoutAChangeNothingIsSent()
    {
        using var page = new RelationshipsPage();

        page.Save();

        Assert.Equal("There are no changes to save.", page.NotSaved);
        Assert.Empty(page.Server.Saved);
    }

    [Fact]
    public void AFailedReadAfterASaveKeepsTheRowsAndTheAnswer()
    {
        using var page = new RelationshipsPage();
        page.Panel.Find("[data-rel-name]").Change("renamed");
        page.Server.LosesReadsAfterSave = true;

        page.Save();

        Assert.Contains("Saved. The stored list could not be read again.", page.Result, StringComparison.Ordinal);
        Assert.Equal("renamed", page.Panel.Find("[data-rel-name]").GetAttribute("value"));
        Assert.Equal(0, page.UnsavedCount);
    }

    [Fact]
    public void RevertingAChangeWhoseSaveWasNotAnsweredIsSent()
    {
        using var page = new RelationshipsPage();
        page.Server.LosesAnswers = true;
        page.Rename("renamed");
        page.Save();
        Assert.Contains("have been read again since", page.Result, StringComparison.Ordinal);

        page.Server.LosesAnswers = false;
        page.Rename("owners");
        page.Save();

        Assert.Equal(["renamed", "owners"], page.Server.Saved.Select(list => Assert.Single(list).Name));
        Assert.Contains("Updated", page.Result, StringComparison.Ordinal);
    }

    [Fact]
    public void AnAnsweredSaveWithoutALaterReadBlocksTheNext()
    {
        using var page = new RelationshipsPage();

        AssertTheNextSaveWaitsForARead(page);
    }

    [Fact]
    public void AnUnansweredSaveWithoutALaterReadBlocksTheNext()
    {
        using var page = new RelationshipsPage();
        page.Server.LosesAnswers = true;

        AssertTheNextSaveWaitsForARead(page);
    }

    private static void AssertTheNextSaveWaitsForARead(RelationshipsPage page)
    {
        page.Server.LosesReadsAfterSave = true;
        page.Rename("renamed");
        page.Save();
        page.Rename("owners");

        page.Save();

        Assert.Contains("could not be read before the save", page.NotSaved, StringComparison.Ordinal);
        Assert.Single(page.Server.Saved);

        page.Server.FailsReads = page.Server.LosesReadsAfterSave = page.Server.LosesAnswers = false;
        page.Save();

        Assert.Equal("owners", Assert.Single(page.Server.Saved[^1]).Name);
        Assert.Empty(page.Panel.FindAll("[data-relationships-not-saved]"));
    }

    [Fact]
    public void TheReasonThatNothingWasSentGoesAwayWithAChange()
    {
        using var page = new RelationshipsPage();
        page.Save();

        page.Rename("renamed");

        Assert.Empty(page.Panel.FindAll("[data-relationships-not-saved]"));
    }

    [Theory]
    [InlineData("[data-rel-remove]")]
    [InlineData("[data-rel-related]")]
    public void TheRequestToCorrectANumberGoesAwayWithTheField(string control)
    {
        using var page = new RelationshipsPage();
        page.Panel.Find("[data-rel-related]").Change("__custom__");
        page.Panel.Find("[data-rel-related-custom]").Change("1.5");
        page.Save();

        var element = page.Panel.Find(control);
        if (control == "[data-rel-remove]") element.Click();
        else element.Change("5");

        page.Panel.WaitForAssertion(() => Assert.Empty(page.Panel.FindAll("[data-relationships-not-saved]")));
    }

    [Fact]
    public void AListEmptiedOnThePageIsNotShownAsStored()
    {
        using var page = new RelationshipsPage();

        page.Panel.Find("[data-rel-remove]").Click();

        Assert.Contains("not saved", page.Panel.Find("[data-relationships-empty]").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void ANumberTypedRightBeforeTheSaveIsSent()
    {
        using var page = new RelationshipsPage();
        page.Panel.Find("[data-rel-esri]").Input("12");

        page.Save();

        Assert.Equal(12, Assert.Single(Assert.Single(page.Server.Saved)).EsriRelationshipId);
    }

    [Fact]
    public void AnEditMadeWhileTheListIsReadIsNotSent()
    {
        using var page = new RelationshipsPage();
        page.Rename("submitted");
        page.Server.HeldRead = new();
        page.Panel.Find("[data-rel-save]").Click();

        page.Rename("half a na");
        page.Server.HeldRead.SetResult();

        page.Panel.WaitForAssertion(() => Assert.Equal("Nothing was saved. The entries changed before the save was sent. Save again.", page.NotSaved));
        Assert.Empty(page.Server.Saved);
        Assert.Equal(["half a na"], page.Names);
    }

    [Fact]
    public void TheRequestToSaveAgainGoesAwayWithTheLastChange()
    {
        using var page = new RelationshipsPage();
        page.Rename("submitted");
        page.Server.HeldRead = new();
        page.Panel.Find("[data-rel-save]").Click();
        page.Rename("renamed");
        page.Server.HeldRead.SetResult();
        page.Panel.WaitForElement("[data-relationships-not-saved]");

        page.Rename("owners");

        page.Panel.WaitForAssertion(() => Assert.Equal(0, page.UnsavedCount));
        Assert.Empty(page.Panel.FindAll("[data-relationships-not-saved]"));
    }

    [Fact]
    public void OnlyTextThatIsNotANumberIsNotSentAsAChange()
    {
        using var page = new RelationshipsPage();
        page.Rename("submitted");
        page.Server.HeldRead = new();
        page.Panel.Find("[data-rel-save]").Click();
        page.Rename("owners");
        page.Browser.ReportInvalidText(page.Panel.Find("[data-rel-esri]").GetAttribute("data-number-input")!);
        page.Panel.Find("[data-rel-esri]").Input("");
        page.Panel.Find("[data-rel-esri]").Blur();

        page.Server.HeldRead.SetResult();

        page.Panel.WaitForAssertion(() => Assert.Equal("There are no changes to save.", page.NotSaved));
        Assert.Empty(page.Server.Saved);
    }

    [Fact]
    public void ASaveIsSentWhenThePageIsOnlyDrawnAgainWhileTheListIsRead()
    {
        using var page = new RelationshipsPage(StoredRelationships.Owners, StoredRelationships.Permits);
        page.Rename("submitted");
        page.Server.HeldRead = new();
        page.Panel.Find("[data-rel-save]").Click();

        page.Panel.Render();
        page.Server.HeldRead.SetResult();

        page.Panel.WaitForAssertion(() => Assert.Contains("Updated", page.Result, StringComparison.Ordinal));
        Assert.Equal(["submitted", "permits"], Assert.Single(page.Server.Saved).Select(relationship => relationship.Name));
    }
}
