using AngleSharp.Dom;
using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

// An import or a reopen makes a new draft the current one. The draft it replaces stays reachable.
public sealed partial class StudioFormDraftReplacementTests
{
    private const string FormTitle = "Hydrants";

    [Fact]
    public void Import_IntoAFormWithAnOpenDraft_NamesTheReplacedDraftAndOpensIt()
    {
        var server = new DraftStoreServer();
        server.Store("form-1", FormTitle);
        using var ctx = CreateContext(server);
        var page = RenderList(ctx);

        SubmitImport(page);

        page.WaitForAssertion(() => Assert.Equal("From the workbook", Title(page)));
        Assert.Equal(
            "Draft version 1 is no longer the current draft of this form. It is still stored on the server.",
            page.Find("[data-replaced-draft] span").TextContent);
        Button(page, "Open draft version 1").Click();
        page.WaitForAssertion(() => Assert.Equal(FormTitle, Title(page)));
        Assert.Contains("Opened draft version 1. Save it to make it the current draft again.", page.Markup, StringComparison.Ordinal);
        Assert.Empty(page.FindAll("[data-replaced-draft]"));
    }

    [Fact]
    public void SavingTheReplacedDraft_NamesTheDraftItReplacesInTurn()
    {
        var server = new DraftStoreServer();
        server.Store("form-1", FormTitle);
        using var ctx = CreateContext(server);
        var page = RenderList(ctx);
        SubmitImport(page);
        page.WaitForAssertion(() => Button(page, "Open draft version 1"));
        Button(page, "Open draft version 1").Click();
        page.WaitForAssertion(() => Assert.Equal(FormTitle, Title(page)));

        Button(page, "Save draft").Click();

        page.WaitForAssertion(() => Assert.Equal(
            "Draft version 2 is no longer the current draft of this form. It is still stored on the server.",
            page.Find("[data-replaced-draft] span").TextContent));
        Button(page, "Open draft version 2").Click();
        page.WaitForAssertion(() => Assert.Equal("From the workbook", Title(page)));
    }

    [Fact]
    public void ReplacedDraft_ThatCannotBeRead_KeepsTheOpenFormAndTheLink()
    {
        var server = new DraftStoreServer { RefusedVersion = 1 };
        server.Store("form-1", FormTitle);
        using var ctx = CreateContext(server);
        var page = RenderList(ctx);
        SubmitImport(page);
        page.WaitForAssertion(() => Button(page, "Open draft version 1"));

        Button(page, "Open draft version 1").Click();

        page.WaitForAssertion(() => Assert.StartsWith(
            "Draft version 1 could not be opened. ",
            page.Find(".sfb-banners .console-warning[role=status]").TextContent,
            StringComparison.Ordinal));
        Assert.Equal("From the workbook", Title(page));
        server.RefusedVersion = null;
        Button(page, "Open draft version 1").Click();
        page.WaitForAssertion(() => Assert.Equal(FormTitle, Title(page)));
        Assert.Empty(page.FindAll(".sfb-banners .console-warning[role=status]"));
    }

    [Fact]
    public void Import_IntoAFormWithoutAnOpenDraft_NamesNoReplacedDraft()
    {
        var server = new DraftStoreServer();
        server.Publish(server.Store("form-1", FormTitle));
        using var ctx = CreateContext(server);
        var page = RenderList(ctx);

        SubmitImport(page);

        page.WaitForAssertion(() => Assert.Equal("From the workbook", Title(page)));
        Assert.Empty(page.FindAll("[data-replaced-draft]"));
    }

    [Fact]
    public void Import_WhenTheFormsCannotBeRead_ImportsNothing()
    {
        var server = new DraftStoreServer();
        server.Store("form-1", FormTitle);
        using var ctx = CreateContext(server);
        var page = RenderList(ctx);
        server.ListFailure = "refused";

        SubmitImport(page);

        page.WaitForAssertion(() => Assert.Equal(
            "The current forms could not be read, so nothing was imported. The Honua server form endpoint could not be reached. Check that the server is running and try again.",
            page.Find("[data-xlsform-import] [role=status]").TextContent));
        Assert.Equal(0, server.Imports);
    }

    [Fact]
    public void Import_WhileItRuns_NoOtherFormCanBeOpened()
    {
        var gate = new TaskCompletionSource();
        var server = new DraftStoreServer { ImportGate = gate.Task };
        server.Store("form-1", FormTitle);
        using var ctx = CreateContext(server);
        var page = RenderList(ctx);

        SubmitImport(page);

        page.WaitForAssertion(() => Assert.Equal(1, server.Imports));
        Assert.True(Button(page, "New form").HasAttribute("disabled"));
        Assert.True(Button(page, FormTitle).HasAttribute("disabled"));
        gate.SetResult();
        page.WaitForAssertion(() => Assert.Equal("From the workbook", Title(page)));
    }

    [Fact]
    public void Import_FinishedAfterAnotherFormWasOpened_LeavesThatFormOpen()
    {
        var gate = new TaskCompletionSource();
        var server = new DraftStoreServer { ImportGate = gate.Task, ImportFormId = "from-workbook" };
        server.Store("form-1", FormTitle);
        using var ctx = CreateContext(server);
        var page = RenderList(ctx);
        SubmitImport(page);
        page.WaitForAssertion(() => Assert.Equal(1, server.Imports));

        var navigation = ctx.Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo(navigation.GetUriWithQueryParameter("formId", "form-1"));
        page.WaitForAssertion(() => Assert.Equal(FormTitle, Title(page)));
        page.Find("input[aria-label='Form title']").Change("Edited while the import ran");
        gate.SetResult();

        page.WaitForAssertion(() => Assert.Contains(
            "Imported hydrants.xlsx as draft version 1 of from-workbook. Open it from the forms list.",
            page.Markup,
            StringComparison.Ordinal));
        Assert.Equal("Edited while the import ran", Title(page));
    }

    [Fact]
    public void Import_FinishedAfterItsFormWasOpened_SaysThatTheOpenDraftIsNoLongerCurrent()
    {
        var gate = new TaskCompletionSource();
        var server = new DraftStoreServer { ImportGate = gate.Task };
        server.Store("form-1", FormTitle);
        using var ctx = CreateContext(server);
        var page = ImportWhileOpening(ctx, server, "form-1");

        gate.SetResult();

        page.WaitForAssertion(() => Assert.Equal(
            "Imported hydrants.xlsx as draft version 2 of form-1. Open it from the forms list. The draft you have open, version 1, is no longer the current draft of this form. Save it to make it the current draft again.",
            page.Find(".sfb-banners [role=status]").TextContent));
        Button(page, "Save draft").Click();
        page.WaitForAssertion(() => Button(page, "Open draft version 2"));
    }

    [Fact]
    public void Import_FinishedAfterAnotherFormWasOpened_NamesTheReplacedDraft()
    {
        var gate = new TaskCompletionSource();
        var server = new DraftStoreServer { ImportGate = gate.Task };
        server.Store("form-1", FormTitle);
        server.Store("form-2", "Valves");
        using var ctx = CreateContext(server);
        var page = ImportWhileOpening(ctx, server, "form-2");

        gate.SetResult();

        page.WaitForAssertion(() => Assert.Equal(
            "Imported hydrants.xlsx as draft version 2 of form-1. Open it from the forms list. Draft version 1 is no longer the current draft of that form. It is still stored on the server.",
            page.Find(".sfb-banners [role=status]").TextContent));
        Assert.Equal("Valves", Title(page));
    }

    [Fact]
    public void Reopen_WithAnOpenDraft_AsksFirstAndNamesTheReplacedDraft()
    {
        var server = new DraftStoreServer();
        using var ctx = CreateContext(server);
        var page = OpenPublishedVersion(ctx, server);
        server.Store("form-1", "Draft of a colleague");

        Button(page, "Reopen as draft").Click();

        page.WaitForAssertion(() => Assert.Equal(
            "This form already has an open draft, version 2. Reopening version 1 makes a new draft the current one.",
            page.Find(".console-confirm-body").TextContent));
        Assert.Equal(2, server.VersionCount("form-1"));
        page.Find("[data-console-confirm-accept]").Click();
        page.WaitForAssertion(() => Assert.Equal(3, server.VersionCount("form-1")));
        page.WaitForAssertion(() => Button(page, "Open draft version 2"));
        Assert.Empty(page.FindAll("[data-console-confirm]"));
    }

    [Fact]
    public void Reopen_KeepingTheOpenDraft_ChangesNothing()
    {
        var server = new DraftStoreServer();
        using var ctx = CreateContext(server);
        var page = OpenPublishedVersion(ctx, server);
        server.Store("form-1", "Draft of a colleague");
        Button(page, "Reopen as draft").Click();
        page.WaitForAssertion(() => Button(page, "Keep the open draft"));

        Button(page, "Keep the open draft").Click();

        Assert.Equal(2, server.VersionCount("form-1"));
        Assert.False(Button(page, "Reopen as draft").HasAttribute("disabled"));
    }

    [Fact]
    public void Reopen_WithoutAnOpenDraft_AsksNothing()
    {
        var server = new DraftStoreServer();
        using var ctx = CreateContext(server);
        var page = OpenPublishedVersion(ctx, server);

        Button(page, "Reopen as draft").Click();

        page.WaitForAssertion(() => Assert.Contains("Reopened version 1 as draft version 2.", page.Markup, StringComparison.Ordinal));
        Assert.Empty(page.FindAll("[data-replaced-draft]"));
    }

    [Fact]
    public void Reopen_WhenOpenDraftsCannotBeRead_ReopensNothing()
    {
        var server = new DraftStoreServer();
        using var ctx = CreateContext(server);
        var page = OpenPublishedVersion(ctx, server);
        server.ListFailure = "refused";

        Button(page, "Reopen as draft").Click();

        page.WaitForAssertion(() => Assert.Contains(
            "The Console could not check for an open draft, so nothing was reopened. The Honua server form endpoint could not be reached. Check that the server is running and try again.",
            page.Markup,
            StringComparison.Ordinal));
        Assert.Equal(1, server.VersionCount("form-1"));

        server.ListFailure = null;
        server.Store("form-1", "Draft of a colleague");
        Button(page, "Reopen as draft").Click();
        page.WaitForAssertion(() => Button(page, "Keep the open draft"));
        Assert.DoesNotContain("could not check for an open draft", page.Markup, StringComparison.Ordinal);
    }

    private static BunitContext CreateContext(DraftStoreServer server)
    {
        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton<IStudioFormPackageDataSource>(new HonuaServerStudioFormPackageDataSource(server.Forms()));
        ctx.Services.AddSingleton<IStudioFormXlsFormDataSource>(new HonuaServerStudioFormXlsFormDataSource(server.XlsForms(), server.Forms()));
        return ctx;
    }

    private static IRenderedComponent<StudioFormBuilderPage> RenderList(BunitContext ctx)
    {
        var page = ctx.Render<StudioFormBuilderPage>();
        page.WaitForAssertion(() => Button(page, FormTitle));
        return page;
    }

    private static IRenderedComponent<StudioFormBuilderPage> OpenPublishedVersion(BunitContext ctx, DraftStoreServer server)
    {
        server.Publish(server.Store("form-1", FormTitle));
        var page = RenderList(ctx);
        Button(page, FormTitle).Click();
        page.WaitForAssertion(() => Button(page, "Reopen as draft"));
        return page;
    }

    private static IRenderedComponent<StudioFormBuilderPage> ImportWhileOpening(BunitContext ctx, DraftStoreServer server, string formId)
    {
        var page = RenderList(ctx);
        SubmitImport(page);
        page.WaitForAssertion(() => Assert.Equal(1, server.Imports));
        var navigation = ctx.Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo(navigation.GetUriWithQueryParameter("formId", formId));
        page.WaitForAssertion(() => Assert.NotNull(Title(page)));
        return page;
    }

    private static void SubmitImport(IRenderedComponent<StudioFormBuilderPage> page)
    {
        Button(page, "Import XLSForm").Click();
        SubmitWorkbook(page);
    }

    private static void SubmitWorkbook(IRenderedComponent<StudioFormBuilderPage> page)
    {
        page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromBinary("PK"u8.ToArray(), "hydrants.xlsx"));
        page.Find("[data-xlsform-import] input[placeholder=inspections]").Input("inspections");
        page.Find("[data-xlsform-import] input[type=number]").Input("7");
        Button(page, "Import").Click();
    }

    private static string? Title(IRenderedComponent<StudioFormBuilderPage> page) =>
        page.Find("input[aria-label='Form title']").GetAttribute("value");

    private static IElement Button(IRenderedComponent<StudioFormBuilderPage> page, string label) =>
        page.FindAll("button").Single(button =>
            button.Closest("[data-sfb-more-menu]") is null &&
            button.TextContent.Trim() == label);
}
