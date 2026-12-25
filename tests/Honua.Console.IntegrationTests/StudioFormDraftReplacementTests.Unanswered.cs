using Bunit;
using Honua.Console.Shell.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

// The server can carry out an import or a reopen whose answer never arrives.
public sealed partial class StudioFormDraftReplacementTests
{
    private const string NoAnswer = "The Honua server form endpoint could not be reached. Check that the server is running and try again.";

    [Fact]
    public void ImportRepeatedAfterALostAnswer_NamesTheDraftFromBeforeTheFirstTry()
    {
        var server = new DraftStoreServer { LoseNextNewDraftAnswer = true };
        server.Store("form-1", FormTitle);
        using var ctx = CreateContext(server);
        var page = RenderList(ctx);

        SubmitImport(page);
        page.WaitForAssertion(() => Assert.Equal(
            $"{NoAnswer} The workbook may have been imported all the same.",
            page.Find("[data-xlsform-import] [role=status]").TextContent));
        server.LoseNextNewDraftAnswer = true;
        Button(page, "Import").Click();
        page.WaitForAssertion(() => Assert.Equal(3, server.VersionCount("form-1")));
        page.WaitForAssertion(() => Assert.False(Button(page, "Import").HasAttribute("disabled")));
        Button(page, "Import").Click();

        page.WaitForAssertion(() => Button(page, "Open draft version 1"));
        Assert.Equal(4, server.VersionCount("form-1"));
        Button(page, "Open draft version 1").Click();
        page.WaitForAssertion(() => Assert.Equal(FormTitle, Title(page)));
    }

    [Fact]
    public void FormOpenedAfterAnImportWithALostAnswer_LinksTheDraftFromBeforeIt()
    {
        var server = new DraftStoreServer { LoseNextNewDraftAnswer = true };
        server.Store("form-1", FormTitle);
        using var ctx = CreateContext(server);
        var page = RenderList(ctx);
        SubmitImport(page);
        page.WaitForAssertion(() => Assert.False(Button(page, "Import").HasAttribute("disabled")));

        Button(page, FormTitle).Click();

        page.WaitForAssertion(() => Assert.Equal("From the workbook", Title(page)));
        Assert.Equal(
            "Draft version 1 is no longer the current draft of this form. It is still stored on the server.",
            page.Find("[data-replaced-draft] span").TextContent);
        Button(page, "Open draft version 1").Click();
        page.WaitForAssertion(() => Assert.Equal(FormTitle, Title(page)));
        Assert.Empty(page.FindAll("[data-replaced-draft]"));
    }

    [Fact]
    public void ImportAfterTheImportedDraftWasSaved_NamesThatDraftToo()
    {
        var server = new DraftStoreServer { LoseNextNewDraftAnswer = true };
        server.Store("form-1", FormTitle);
        using var ctx = CreateContext(server);
        var page = RenderList(ctx);
        SubmitImport(page);
        page.WaitForAssertion(() => Assert.False(Button(page, "Import").HasAttribute("disabled")));
        Button(page, FormTitle).Click();
        page.WaitForAssertion(() => Assert.Equal("From the workbook", Title(page)));
        page.Find("input[aria-label='Form title']").Change(FormTitle);
        Button(page, "Save draft").Click();
        page.WaitForAssertion(() => Assert.Equal(FormTitle, server.Version("form-1", 2).Package.Title));
        page.WaitForAssertion(() => Assert.False(Button(page, "Back to forms").HasAttribute("disabled")));
        Button(page, "Back to forms").Click();
        page.WaitForAssertion(() => Button(page, FormTitle));

        SubmitImport(page);

        page.WaitForAssertion(() => Button(page, "Open draft version 2"));
        Button(page, "Open draft version 1");
    }

    [Fact]
    public void ReopenRepeatedAfterALostAnswer_NamesTheDraftFromBeforeTheFirstTry()
    {
        var server = new DraftStoreServer { LoseNextNewDraftAnswer = true };
        using var ctx = CreateContext(server);
        var page = OpenPublishedVersion(ctx, server);
        server.Store("form-1", "Draft of a colleague");

        Reopen(page);
        page.WaitForAssertion(() => Assert.Equal(
            $"{NoAnswer} The version may have been reopened all the same.",
            page.Find(".sfb-banners .console-warning[role=status]").TextContent));
        Assert.Equal(3, server.VersionCount("form-1"));
        Assert.Empty(page.FindAll("[data-replaced-draft]"));
        Reopen(page);

        page.WaitForAssertion(() => Button(page, "Open draft version 2"));
        Button(page, "Open draft version 2").Click();
        page.WaitForAssertion(() => Assert.Equal("Draft of a colleague", Title(page)));
    }

    [Fact]
    public void Import_FailedAfterAnotherFormWasOpened_SaysSo()
    {
        var gate = new TaskCompletionSource();
        var server = new DraftStoreServer { ImportGate = gate.Task, LoseNextNewDraftAnswer = true };
        server.Store("form-1", FormTitle);
        server.Store("form-2", "Valves");
        using var ctx = CreateContext(server);
        var page = ImportWhileOpening(ctx, server, "form-2");

        gate.SetResult();

        page.WaitForAssertion(() => Assert.Equal(
            $"XLSForm import: {NoAnswer} The workbook may have been imported all the same.",
            page.Find(".sfb-banners .console-warning[role=status]").TextContent));
        Assert.Equal("Valves", Title(page));
    }

    [Fact]
    public void Import_FinishedWhileAnOlderDraftIsOpen_IsTheDraftThatSavingReplaces()
    {
        var gate = new TaskCompletionSource();
        var server = new DraftStoreServer { LoseNextNewDraftAnswer = true };
        server.Store("form-1", FormTitle);
        using var ctx = CreateContext(server);
        var page = RenderList(ctx);
        SubmitImport(page);
        page.WaitForAssertion(() => Assert.False(Button(page, "Import").HasAttribute("disabled")));
        server.ImportGate = gate.Task;
        Button(page, "Import").Click();
        page.WaitForAssertion(() => Assert.Equal(2, server.Imports));
        var navigation = ctx.Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo(navigation.GetUriWithQueryParameter("formId", "form-1"));
        page.WaitForAssertion(() => Button(page, "Open draft version 1"));
        Button(page, "Open draft version 1").Click();
        page.WaitForAssertion(() => Assert.Equal(FormTitle, Title(page)));

        gate.SetResult();
        page.WaitForAssertion(() => Assert.Contains("Imported hydrants.xlsx as draft version 3 of form-1.", page.Markup, StringComparison.Ordinal));
        Button(page, "Save draft").Click();

        page.WaitForAssertion(() => Button(page, "Open draft version 3"));
    }

    [Fact]
    public void Import_WhenThePageMovesOnWhileTheImportedFormLoads_NamesTheImportedAndTheReplacedDraft()
    {
        var gate = new TaskCompletionSource();
        var server = new DraftStoreServer { ImportedFormGate = gate.Task };
        server.Store("form-1", FormTitle);
        server.Store("form-2", "Valves");
        using var ctx = CreateContext(server);
        var page = RenderList(ctx);
        SubmitImport(page);
        page.WaitForAssertion(() => Assert.Equal(2, server.VersionCount("form-1")));
        page.WaitForAssertion(() => Assert.Equal(1, server.HeldReads));

        var navigation = ctx.Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo(navigation.GetUriWithQueryParameter("formId", "form-2"));
        page.WaitForAssertion(() => Assert.Equal("Valves", Title(page)));
        gate.SetResult();

        page.WaitForAssertion(() => Assert.Equal(
            "Imported hydrants.xlsx as draft version 2 of form-1. Open it from the forms list. Draft version 1 is no longer the current draft of that form. It is still stored on the server.",
            page.Find(".sfb-banners [role=status]").TextContent));
        Assert.Equal("Valves", Title(page));
        Assert.Empty(page.FindAll("[data-replaced-draft]"));
    }

    [Fact]
    public void Import_WhenItsFormLoadsBeforeTheFormOpenedInstead_StillSaysThatItFinished()
    {
        var imported = new TaskCompletionSource();
        var list = new TaskCompletionSource();
        var server = new DraftStoreServer { ImportedFormGate = imported.Task };
        server.Store("form-1", FormTitle);
        server.Store("form-2", "Valves");
        using var ctx = CreateContext(server);
        var page = RenderList(ctx);
        SubmitImport(page);
        page.WaitForAssertion(() => Assert.Equal(1, server.HeldReads));
        server.ListGate = list.Task;
        var navigation = ctx.Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo(navigation.GetUriWithQueryParameter("formId", "form-2"));

        imported.SetResult();
        page.WaitForAssertion(() => Assert.Equal(0, server.HeldReads));
        list.SetResult();

        page.WaitForAssertion(() => Assert.Equal("Valves", Title(page)));
        page.WaitForAssertion(() => Assert.StartsWith(
            "Imported hydrants.xlsx as draft version 2 of form-1. Open it from the forms list.",
            page.Find(".sfb-banners [role=status]").TextContent,
            StringComparison.Ordinal));
    }

    [Fact]
    public void Import_FinishedWhileTheListLoads_SaysThatItFinished()
    {
        var import = new TaskCompletionSource();
        var list = new TaskCompletionSource();
        var server = new DraftStoreServer { ImportGate = import.Task };
        server.Store("form-1", FormTitle);
        server.Store("form-2", "Valves");
        using var ctx = CreateContext(server);
        var page = ImportWhileOpening(ctx, server, "form-2");
        server.ListGate = list.Task;
        Button(page, "Back to forms").Click();

        import.SetResult();
        page.WaitForAssertion(() => Assert.Equal(2, server.VersionCount("form-1")));
        list.SetResult();

        page.WaitForAssertion(() => Assert.Contains(
            "Imported hydrants.xlsx as draft version 2 of form-1. Open it from the forms list.",
            page.Markup,
            StringComparison.Ordinal));
    }

    private static void Reopen(IRenderedComponent<StudioFormBuilderPage> page)
    {
        Button(page, "Reopen as draft").Click();
        page.WaitForAssertion(() => page.Find("[data-console-confirm-accept]"));
        page.Find("[data-console-confirm-accept]").Click();
    }
}
