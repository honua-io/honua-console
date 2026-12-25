using Bunit;
using Honua.Console.Shell.Pages;

namespace Honua.Console.IntegrationTests;

// What the page remembers from before a command is compared with the stored versions before it is shown.
public sealed partial class StudioFormDraftReplacementTests
{
    [Fact]
    public void ReopenAfterAFailedImport_DoesNotNameADraftThatSomebodyElsePublished()
    {
        var server = new DraftStoreServer { DropNextNewDraft = true };
        var draft = server.Store("form-1", FormTitle);
        using var ctx = CreateContext(server);
        var page = RenderList(ctx);
        FailImport(page);
        server.Publish(draft);

        Button(page, FormTitle).Click();
        page.WaitForAssertion(() => Button(page, "Reopen as draft"));
        Button(page, "Reopen as draft").Click();

        page.WaitForAssertion(() => Assert.Contains("Reopened version 1 as draft version 2.", page.Markup, StringComparison.Ordinal));
        Assert.Empty(EarlierDrafts(page));
    }

    [Fact]
    public void ReopenAfterAFailedImport_DoesNotNameADraftPublishedOnThisPage()
    {
        var server = new DraftStoreServer { DropNextNewDraft = true };
        server.Store("form-1", FormTitle);
        using var ctx = CreateContext(server);
        var page = RenderList(ctx);
        FailImport(page);
        Button(page, FormTitle).Click();
        page.WaitForAssertion(() => Button(page, "Validate"));
        Button(page, "Validate").Click();
        page.WaitForAssertion(() => Assert.Contains("Server validation passed.", page.Markup, StringComparison.Ordinal));
        page.Find(".sfb-offline-review-check input").Change(true);

        Button(page, "Publish").Click();
        page.WaitForAssertion(() => Button(page, "Reopen as draft"));
        Button(page, "Reopen as draft").Click();

        page.WaitForAssertion(() => Assert.Contains("Reopened version 1 as draft version 2.", page.Markup, StringComparison.Ordinal));
        Assert.Empty(EarlierDrafts(page));
    }

    [Fact]
    public void ImportAfterAFailedImport_NamesTheRememberedDraftAndTheOneItReplaced()
    {
        var server = new DraftStoreServer { DropNextNewDraft = true };
        server.Publish(server.Store("form-1", FormTitle));
        server.Store("form-1", FormTitle);
        using var ctx = CreateContext(server);
        var page = RenderList(ctx);
        FailImport(page);
        server.Store("form-1", "Draft of a colleague");

        Button(page, "Import").Click();

        page.WaitForAssertion(() => Assert.Equal(
            [
                "Draft version 2 is no longer the current draft of this form. It is still stored on the server.",
                "Draft version 3 is no longer the current draft of this form. It is still stored on the server."
            ],
            EarlierDrafts(page)));
        Button(page, "Open draft version 3").Click();
        page.WaitForAssertion(() => Assert.Equal("Draft of a colleague", Title(page)));
        Assert.Equal(["Draft version 2 is no longer the current draft of this form. It is still stored on the server."], EarlierDrafts(page));
    }

    [Fact]
    public void AFailedImport_NamesADraftOnlyInTheFormWhereItWasReplaced()
    {
        var server = new DraftStoreServer { DropNextNewDraft = true };
        server.Store("form-1", FormTitle);
        server.Store("form-2", "Valves");
        using var ctx = CreateContext(server);
        var page = RenderList(ctx);
        FailImport(page);
        server.Store("form-2", "Valves");

        Button(page, FormTitle).Click();
        page.WaitForAssertion(() => Assert.Equal(FormTitle, Title(page)));
        Assert.Empty(EarlierDrafts(page));
        Button(page, "Back to forms").Click();
        page.WaitForAssertion(() => Button(page, "Valves"));
        Button(page, "Valves").Click();

        page.WaitForAssertion(() => Assert.Equal(
            ["Draft version 1 is no longer the current draft of this form. It is still stored on the server."],
            EarlierDrafts(page)));
    }

    [Fact]
    public void Import_WhenTheStoredVersionsCannotBeRead_SaysSoAndNamesTheDraftLater()
    {
        var server = new DraftStoreServer { RefuseVersionList = true };
        server.Store("form-1", FormTitle);
        using var ctx = CreateContext(server);
        var page = RenderList(ctx);

        SubmitImport(page);

        page.WaitForAssertion(() => Assert.StartsWith(
            "The Console could not check which earlier drafts of form-1 are still stored. ",
            page.Find("[data-replaced-draft-problem]").TextContent,
            StringComparison.Ordinal));
        Assert.Empty(EarlierDrafts(page));
        server.RefuseVersionList = false;
        Button(page, "Back to forms").Click();
        page.WaitForAssertion(() => Button(page, "From the workbook"));
        Button(page, "From the workbook").Click();
        page.WaitForAssertion(() => Button(page, "Open draft version 1"));
        Assert.Empty(page.FindAll("[data-replaced-draft-problem]"));
    }

    [Fact]
    public void Save_OverANewerDraftOfSomebodyElse_NamesThatDraft()
    {
        var server = new DraftStoreServer();
        server.Store("form-1", FormTitle);
        using var ctx = CreateContext(server);
        var page = RenderList(ctx);
        Button(page, FormTitle).Click();
        page.WaitForAssertion(() => Assert.Equal(FormTitle, Title(page)));
        server.Store("form-1", "Draft of a colleague");

        Button(page, "Save draft").Click();

        page.WaitForAssertion(() => Button(page, "Open draft version 2"));
        Assert.Single(EarlierDrafts(page));
    }

    [Fact]
    public void SaveRepeatedAfterALostAnswer_NamesTheDraftFromBeforeTheFirstTry()
    {
        var server = new DraftStoreServer { LoseNextSaveAnswer = true };
        server.Store("form-1", FormTitle);
        using var ctx = CreateContext(server);
        var page = RenderList(ctx);
        Button(page, FormTitle).Click();
        page.WaitForAssertion(() => Assert.Equal(FormTitle, Title(page)));
        server.Store("form-1", "Draft of a colleague");
        Button(page, "Save draft").Click();
        page.WaitForAssertion(() => page.Find(".sfb-banners .console-warning[role=status]"));

        Button(page, "Save draft").Click();

        page.WaitForAssertion(() => Button(page, "Open draft version 2"));
    }

    [Fact]
    public void OpeningAnEarlierDraftThatIsCurrentAgain_DoesNotSayThatSavingMakesItCurrent()
    {
        var server = new DraftStoreServer();
        var draft = server.Store("form-1", FormTitle);
        using var ctx = CreateContext(server);
        var page = RenderList(ctx);
        SubmitImport(page);
        page.WaitForAssertion(() => Button(page, "Open draft version 1"));
        server.SaveElsewhere(draft, "Saved by a colleague");

        Button(page, "Open draft version 1").Click();

        page.WaitForAssertion(() => Assert.Equal("Saved by a colleague", Title(page)));
        Assert.Equal("Opened draft version 1.", page.Find(".sfb-banners [role=status]").TextContent);
        Assert.Empty(EarlierDrafts(page));
    }

    [Fact]
    public void AnEarlierDraftThatWasOpenedAndLeft_IsOfferedAgain()
    {
        var server = new DraftStoreServer();
        server.Store("form-1", FormTitle);
        using var ctx = CreateContext(server);
        var page = RenderList(ctx);
        SubmitImport(page);
        page.WaitForAssertion(() => Button(page, "Open draft version 1"));
        Button(page, "Open draft version 1").Click();
        page.WaitForAssertion(() => Assert.Equal(FormTitle, Title(page)));
        Assert.Empty(EarlierDrafts(page));

        LeaveAndOpen(page, "From the workbook");

        page.WaitForAssertion(() => Assert.Equal([NoLongerCurrent(1)], EarlierDrafts(page)));
    }

    [Fact]
    public void TwoEarlierDraftsOfWhichOneWasOpenedAndLeft_AreBothOfferedAgain()
    {
        var server = new DraftStoreServer();
        server.Store("form-1", FormTitle);
        using var ctx = CreateContext(server);
        var page = RenderList(ctx);
        SubmitImport(page);
        page.WaitForAssertion(() => Button(page, "Open draft version 1"));
        LeaveAndOpen(page, "Import XLSForm");
        SubmitWorkbook(page);
        page.WaitForAssertion(() => Assert.Equal([NoLongerCurrent(1), NoLongerCurrent(2)], EarlierDrafts(page)));
        Button(page, "Open draft version 1").Click();
        page.WaitForAssertion(() => Assert.Equal([NoLongerCurrent(2)], EarlierDrafts(page)));

        LeaveAndOpen(page, "From the workbook");

        page.WaitForAssertion(() => Assert.Equal([NoLongerCurrent(1), NoLongerCurrent(2)], EarlierDrafts(page)));
    }

    [Fact]
    public void Reopen_WhenAnotherDraftIsCurrentAtTheConfirmation_AsksAgain()
    {
        var server = new DraftStoreServer();
        using var ctx = CreateContext(server);
        var page = OpenPublishedVersion(ctx, server);
        server.Store("form-1", "Draft of a colleague");
        Button(page, "Reopen as draft").Click();
        page.WaitForAssertion(() => Assert.Equal("Replace draft version 2?", page.Find("#console-confirm-title").TextContent));
        server.Store("form-1", "Newer draft of a colleague");

        page.Find("[data-console-confirm-accept]").Click();

        page.WaitForAssertion(() => Assert.Equal("Replace draft version 3?", page.Find("#console-confirm-title").TextContent));
        Assert.Equal(3, server.VersionCount("form-1"));
        page.Find("[data-console-confirm-accept]").Click();
        page.WaitForAssertion(() => Button(page, "Open draft version 3"));
        Assert.Equal(4, server.VersionCount("form-1"));
        Assert.Empty(page.FindAll("[data-console-confirm]"));
    }

    private static void LeaveAndOpen(IRenderedComponent<StudioFormBuilderPage> page, string button)
    {
        Button(page, "Back to forms").Click();
        page.WaitForAssertion(() => Button(page, button));
        Button(page, button).Click();
    }

    private static string NoLongerCurrent(int version) =>
        $"Draft version {version} is no longer the current draft of this form. It is still stored on the server.";

    private static void FailImport(IRenderedComponent<StudioFormBuilderPage> page)
    {
        SubmitImport(page);
        page.WaitForAssertion(() => Assert.StartsWith(NoAnswer, page.Find("[data-xlsform-import] [role=status]").TextContent, StringComparison.Ordinal));
        page.WaitForAssertion(() => Assert.False(Button(page, "Import").HasAttribute("disabled")));
    }

    private static string[] EarlierDrafts(IRenderedComponent<StudioFormBuilderPage> page) =>
        [.. page.FindAll("[data-replaced-draft] span").Select(sentence => sentence.TextContent)];
}
