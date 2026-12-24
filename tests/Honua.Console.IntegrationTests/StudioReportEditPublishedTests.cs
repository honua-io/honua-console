using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed class StudioReportEditPublishedTests
{
    private const string TitleInput = ".studio-report-name";
    private const string DescriptionInput = ".studio-report-inspector textarea[rows='2']";
    private const string NarrativeInput = ".studio-report-inspector textarea[rows='3']";
    private const string VisibilityInput = ".studio-report-inspector-body select";
    private const string EmbeddingInput = ".studio-report-inspector-body input[type='checkbox']";

    [Fact]
    public void EditingAPublishedReport_ShowsItsSavedContent()
    {
        using var view = new ReportEditor();

        view.Click("Edit / republish");

        Assert.Equal("Public works overview", view.Page.Find(TitleInput).GetAttribute("value"));
        Assert.Equal("Context for the month.", view.Page.Find(".studio-report-narrative").TextContent);
        Assert.Equal(2, view.Page.FindAll("[data-report-embed]").Count);
        Assert.Equal("v3", view.Page.Find("[data-report-bindings] input[placeholder='latest']").GetAttribute("value"));
        Assert.False(view.IsDirty);
    }

    [Fact]
    public void AReportAnotherAdministratorPublished_CanBeEditedAndRepublished()
    {
        using var view = new ReportEditor();
        view.Server.ReaderStatus = System.Net.HttpStatusCode.Forbidden;

        view.Click("Edit / republish");

        Assert.Empty(view.Page.FindAll("[data-report-content-issue]"));
        view.Page.Find(TitleInput).Input("Edited by a colleague");
        view.Click("Republish…");
        Assert.Contains("Edited by a colleague", view.Server.Document, StringComparison.Ordinal);
    }

    [Fact]
    public void RepublishingAReport_KeepsEverythingThatWasNotEdited()
    {
        using var view = new ReportEditor();
        view.Click("Edit / republish");

        view.Page.Find(TitleInput).Input("Public works, edited");
        view.Click("Republish…");

        var saved = view.Server.LastBody.GetProperty("contentPayload").GetString()!;
        var expected = FakePublicationServer.SavedReport.Replace("Public works overview", "Public works, edited", StringComparison.Ordinal);
        Assert.True(System.Text.Json.Nodes.JsonNode.DeepEquals(
            System.Text.Json.Nodes.JsonNode.Parse(expected), System.Text.Json.Nodes.JsonNode.Parse(saved)), saved);
        Assert.Contains("9007199254740993", saved, StringComparison.Ordinal);
        Assert.Equal("svc-1", view.Server.LastBody.GetProperty("dependencies")[0].GetProperty("refId").GetString());
        Assert.Equal("import-7", view.Server.LastBody.GetProperty("provenance")[0].GetProperty("refId").GetString());
        Assert.Equal(-158.3, view.Server.LastBody.GetProperty("defaultViewBbox").GetProperty("minX").GetDouble());
        Assert.Equal(41, view.Server.LastBody.GetProperty("sourceMetadataRevision").GetInt64());
        Assert.Equal("metadata-41", view.Server.LastBody.GetProperty("sourceMetadataEtag").GetString());
        Assert.False(view.IsDirty);
    }

    [Fact]
    public void AddingAPanelToAPublishedReport_KeepsTheSavedPanels()
    {
        using var view = new ReportEditor();
        view.Click("Edit / republish");
        view.Click("Add binding");
        view.Page.FindAll("[data-report-bindings] input[placeholder='incidents']")[^1].Change("roads");
        view.Page.FindAll("[data-report-bindings] input[placeholder='content:incidents']")[^1].Change("content:roads");
        view.Click("+ Panel");
        view.Page.Find("[data-report-inspector='panel'] input[placeholder='incidents']").Change("roads");

        view.Click("Republish…");

        Assert.Contains("By district", view.Server.Document, StringComparison.Ordinal);
        Assert.Contains("Context for the month.", view.Server.Document, StringComparison.Ordinal);
        Assert.Contains("content:roads", view.Server.Document, StringComparison.Ordinal);
    }

    [Fact]
    public void AReportWhoseContentCannotBeRead_CannotBeRepublishedUntilItLoads()
    {
        using var view = new ReportEditor();
        view.Server.DocumentStatus = System.Net.HttpStatusCode.Forbidden;

        view.Click("Edit / republish");

        Assert.Contains("could not be loaded", view.Page.Find("[data-report-content-issue]").TextContent, StringComparison.Ordinal);
        Assert.True(view.Button("Republish…").HasAttribute("disabled"));
        Assert.Empty(view.Page.FindAll("[data-report-outline]"));

        view.Server.DocumentStatus = System.Net.HttpStatusCode.OK;
        view.Click("Try again");

        Assert.Empty(view.Page.FindAll("[data-report-content-issue]"));
        Assert.Equal(2, view.Page.FindAll("[data-report-embed]").Count);
        Assert.False(view.Button("Republish…").HasAttribute("disabled"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{\"format\":\"another.format.v2\",\"title\":\"A\",\"panels\":[],\"bindings\":[]}")]
    [InlineData("{\"format\":\"honua.report-document.v1\",\"title\":\"A\",\"panels\":{\"a\":1},\"bindings\":[]}")]
    [InlineData("{\"format\":\"honua.report-document.v1\",\"title\":\"A\",\"panels\":[\"a\"],\"bindings\":[]}")]
    [InlineData("{\"format\":\"honua.report-document.v1\",\"title\":{\"en\":\"A\"},\"panels\":[],\"bindings\":[]}")]
    public void AReportTheEditorCannotRepresent_CannotBeRepublished(string? document)
    {
        using var view = new ReportEditor();
        view.Server.Document = document;

        view.Click("Edit / republish");

        Assert.Single(view.Page.FindAll("[data-report-content-issue]"));
        Assert.True(view.Button("Republish…").HasAttribute("disabled"));
    }

    [Fact]
    public void AReportWhoseActiveVersionIsNotListed_CannotBeRepublished()
    {
        using var view = new ReportEditor();
        view.Server.ListsActiveVersion = false;

        view.Click("Edit / republish");

        Assert.Contains("version", view.Page.Find("[data-report-content-issue]").TextContent, StringComparison.Ordinal);
        Assert.True(view.Button("Republish…").HasAttribute("disabled"));
    }

    [Fact]
    public void Republishing_ReportsAConflictWhenSomeoneElsePublishedFirst()
    {
        using var view = new ReportEditor();
        view.Click("Edit / republish");
        view.Page.Find(TitleInput).Input("Mine");
        view.Server.ChangeElsewhere();

        view.Click("Republish…");

        Assert.Equal("etag-1", view.Server.LastBody.GetProperty("expectedEtag").GetString());
        Assert.Contains("changed since", view.Page.Find("[role='status']").TextContent, StringComparison.Ordinal);
        Assert.True(view.IsDirty);
    }

    [Fact]
    public void RepublishingTwice_UsesTheTokenOfTheFirstRepublish()
    {
        using var view = new ReportEditor();
        view.Click("Edit / republish");
        view.Page.Find(TitleInput).Input("First");
        view.Click("Republish…");
        view.Page.Find(TitleInput).Input("Second");
        view.Click("Republish…");

        Assert.Equal("etag-2", view.Server.LastBody.GetProperty("expectedEtag").GetString());
        Assert.False(view.IsDirty);
    }

    [Fact]
    public void RollingBack_ReportsAConflictWhenSomeoneElsePublishedFirst()
    {
        using var view = new ReportEditor();
        view.Server.ChangeElsewhere();

        view.Click("Roll back to r1");

        Assert.Equal("etag-1", view.Server.LastBody.GetProperty("expectedEtag").GetString());
        Assert.Contains("changed since", view.Page.Find("[role='status']").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void AChangedAccessSetting_MustBeAppliedBeforeRepublishing()
    {
        using var view = new ReportEditor();
        view.Click("Edit / republish");

        view.Page.Find(VisibilityInput).Change("private");

        Assert.True(view.Button("Republish…").HasAttribute("disabled"));
        Assert.Contains("Choose Update policy", view.Page.Markup, StringComparison.Ordinal);

        view.Click("Update policy");

        Assert.Equal("private", view.Server.Visibility);
        Assert.False(view.Button("Republish…").HasAttribute("disabled"));
        Assert.False(view.IsDirty);
    }

    [Theory]
    [InlineData("share")]
    [InlineData("access")]
    public void AnonymousSharing_IsNamedOnTheReportInTheEditorAndAfterAPolicyUpdate(string member)
    {
        using var view = new ReportEditor(new() { OpenThrough = member });
        Assert.Contains("anyone can open it", view.Page.Find("[data-report-open-to-anyone]").TextContent, StringComparison.Ordinal);
        view.Click("Edit / republish");
        view.Page.Find(VisibilityInput).Change("private");
        Assert.Contains("visibility private", view.Page.Find("[data-report-anonymous-sharing]").TextContent, StringComparison.Ordinal);

        view.Click("Update policy");

        Assert.Equal("private", view.Server.Visibility);
        Assert.Equal(7, view.Server.LastBody.GetProperty("embed").GetProperty("futureLimit").GetInt32());
        Assert.Contains("(embed on). Anonymous sharing is on", view.Page.Markup, StringComparison.Ordinal);
        view.Page.Find(VisibilityInput).Change("public");
        Assert.Empty(view.Page.FindAll("[data-report-anonymous-sharing]"));
    }

    [Fact]
    public void AReportWithoutAnonymousSharing_HasNoSuchNotice()
    {
        using var view = new ReportEditor();
        view.Click("Edit / republish");

        Assert.DoesNotContain("Anonymous sharing", view.Page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void AChangedEmbeddingSetting_CountsAsUnsavedAndMustBeApplied()
    {
        using var view = new ReportEditor();
        view.Click("Edit / republish");

        view.Page.Find(EmbeddingInput).Change(false);

        Assert.True(view.IsDirty);
        Assert.True(view.Button("Republish…").HasAttribute("disabled"));
    }

    [Fact]
    public void UpdatingThePolicy_KeepsContentEditsUnsaved()
    {
        using var view = new ReportEditor();
        view.Click("Edit / republish");
        view.Page.Find(TitleInput).Input("Not saved yet");
        view.Page.Find(VisibilityInput).Change("private");

        view.Click("Update policy");

        Assert.Equal("private", view.Server.Visibility);
        Assert.True(view.IsDirty);
        Assert.Equal("Not saved yet", view.Page.Find(TitleInput).GetAttribute("value"));

        view.Click("Republish…");
        Assert.Equal("etag-2", view.Server.LastBody.GetProperty("expectedEtag").GetString());
        Assert.False(view.IsDirty);
    }

    [Theory]
    [InlineData(DescriptionInput)]
    [InlineData(NarrativeInput)]
    public void EditingReportText_CountsAsUnsaved(string input)
    {
        using var view = new ReportEditor();
        view.Click("Edit / republish");

        view.Page.Find(input).Change("Changed text");

        Assert.True(view.IsDirty);
    }

    [Theory]
    [InlineData("Close")]
    [InlineData("New report")]
    [InlineData("Open report publication")]
    [InlineData("Edit / republish")]
    [InlineData("Roll back to r1")]
    public void LeavingAnEditedReport_AsksBeforeDiscarding(string action)
    {
        using var view = new ReportEditor();
        view.Click("Edit / republish");
        view.Page.Find(TitleInput).Input("Not saved yet");

        view.Click(action);

        Assert.Equal("Not saved yet", view.Page.Find(TitleInput).GetAttribute("value"));
        view.Click("Keep editing");
        Assert.Equal("Not saved yet", view.Page.Find(TitleInput).GetAttribute("value"));
        Assert.True(view.IsDirty);

        view.Click(action);
        view.Page.Find("[data-console-confirm-accept]").Click();
        view.Page.WaitForAssertion(() => Assert.False(view.IsDirty));
        Assert.DoesNotContain("Not saved yet", view.Page.Markup, StringComparison.Ordinal);
    }

    private sealed class ReportEditor : IDisposable
    {
        private readonly BunitContext _context = new();

        public ReportEditor(FakePublicationServer? server = null)
        {
            Server = server ?? new();
            _context.JSInterop.Mode = JSRuntimeMode.Loose;
            var baseUri = new Uri("https://honua.test");
            var client = new HonuaContentPublicationHttpClient(new HttpClient(Server) { BaseAddress = baseUri }, new(baseUri));
            _context.Services.AddSingleton<IStudioReportPublicationDataSource>(new HonuaServerStudioReportPublicationDataSource(client));
            var navigation = _context.Services.GetRequiredService<NavigationManager>();
            navigation.NavigateTo(navigation.GetUriWithQueryParameter("publicationId", FakePublicationServer.PublicationId));
            Page = _context.Render<StudioReportBuilderPage>();
            Page.WaitForElement("[data-report-publication]");
        }

        public FakePublicationServer Server { get; }

        public IRenderedComponent<StudioReportBuilderPage> Page { get; }

        public bool IsDirty => Page.FindComponent<UnsavedChangesGuard>().Instance.IsDirty;

        public AngleSharp.Dom.IElement Button(string text) =>
            Page.FindAll("button").Single(button => button.TextContent.Trim() == text);

        public void Click(string text)
        {
            var button = Button(text);
            Assert.False(button.HasAttribute("disabled"), $"'{text}' is disabled");
            if (button.GetAttribute("type") == "submit")
            {
                Page.Find("form").Submit();
            }
            else
            {
                button.Click();
            }

            Page.WaitForState(() => !Page.FindAll("button").First(candidate => candidate.TextContent.Trim() == "New report").HasAttribute("disabled"));
        }

        public void Dispose() => _context.Dispose();
    }
}
