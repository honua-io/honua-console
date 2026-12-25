using System.Text.Json.Nodes;
using AngleSharp.Dom;
using Bunit;

namespace Honua.Console.IntegrationTests.EditorRoundTrips;

[Collection(EditorRoundTripCollection.Name)]
public sealed class EditorRoundTripTests(EditorRoundTripFixture server)
{
    public static TheoryData<string> Editors =>
        [.. StoredDocumentEditors.All.Where(editor => editor is not ReportContentEditor).Select(editor => editor.Name)];

    [SkippableTheory]
    [MemberData(nameof(Editors))]
    public async Task SavingWithoutAChange_KeepsTheWholeDocument(string name)
    {
        var editor = await SeedAsync(name);
        var stored = await editor.ReadAsync();
        using var console = new LiveConsole(server);

        var page = editor.Open(console);
        editor.VisitEveryMode(page);
        var outcome = editor.Save(console, page);

        Assert.Empty(UnexpectedDifferences(editor, stored, await editor.ReadAsync()));
        Assert.Equal(editor.OutcomeOfAnUnchangedSave, outcome);
    }

    [SkippableTheory]
    [MemberData(nameof(Editors))]
    public async Task ChangingOneControl_ChangesOnlyThatPath(string name)
    {
        var editor = await SeedAsync(name);
        var stored = await editor.ReadAsync();
        using var console = new LiveConsole(server);

        var page = editor.Open(console);
        editor.Change(page);
        var outcome = editor.Save(console, page);

        var differences = UnexpectedDifferences(editor, stored, await editor.ReadAsync());
        Assert.True(
            editor.PathsTheChangeTouches.Order().SequenceEqual(differences.Select(difference => difference.Path).Order()),
            $"Expected only {string.Join(", ", editor.PathsTheChangeTouches)} to change, but the outcome was {outcome}, with:\n{string.Join("\n", differences)}\nThe page shows: {page.ShownText()}");
        Assert.Equal(editor.OutcomeOfTheChange, outcome);
    }

    [SkippableFact]
    public async Task SavingAReportWithoutAChange_KeepsItsContent()
    {
        await SkipWhenTheServerCannotReturnReportContentAsync();
        await SavingWithoutAChange_KeepsTheWholeDocument(new ReportContentEditor().Name);
    }

    [SkippableFact]
    public async Task ChangingAReport_ChangesOnlyThatPart()
    {
        await SkipWhenTheServerCannotReturnReportContentAsync();
        await ChangingOneControl_ChangesOnlyThatPath(new ReportContentEditor().Name);
    }

    [SkippableFact]
    public async Task AnInvalidCustomFieldEntry_IsRefusedAndTheStoredValueStays()
    {
        var editor = (LayerDiscoveryEditor)await SeedAsync(new LayerDiscoveryEditor().Name);
        var stored = await editor.ReadAsync();
        using var console = new LiveConsole(server, "review_year");

        var page = editor.Open(console);
        page.Await("[data-discovery-custom='review_year']").Change(string.Empty);

        Assert.Equal(SaveOutcome.Refused, editor.Save(console, page));
        Assert.Empty(JsonDifference.Between(stored, await editor.ReadAsync()));
    }

    [SkippableFact]
    public async Task RepublishingAReport_WhenItsContentCannotBeRead_IsRefused()
    {
        var report = (ReportAccessEditor)await SeedAsync(new ReportAccessEditor().Name);
        var stored = await report.ReadAsync();
        using var console = new LiveConsole(server);

        var page = report.Open(console);

        Assert.NotNull(page.Await("[data-report-content-issue]"));
        Assert.True(page.FindAll("button").Single(button => button.TextContent.StartsWith("Republish", StringComparison.Ordinal)).IsDisabled());
        Assert.Empty(JsonDifference.Between(stored, await report.ReadAsync()));
    }

    [SkippableFact]
    public async Task AForm_OffersTheFieldsOfTheLayerItNames()
    {
        Skip.If(server.SkipReason is not null, server.SkipReason ?? string.Empty);
        var formId = await FormEditor.CreateAsync(server, SeededLayer.InspectionsIndexInService);
        using var console = new LiveConsole(server);

        var page = FormEditor.Open(console, formId);
        page.Await("[data-palette-tab='layer']").Click();
        page.Await("[data-layer-column]");

        var offered = page.FindAll("[data-layer-column]").Select(column => column.GetAttribute("data-layer-column")).ToArray();
        Assert.Contains("result", offered);
        Assert.DoesNotContain("floors", offered);
    }

    private async Task SkipWhenTheServerCannotReturnReportContentAsync()
    {
        var report = (ReportContentEditor)await SeedAsync(new ReportContentEditor().Name);
        var (status, _) = await report.TryReadContentAsync();
        Skip.If(status == 404, "This server version does not return the content of a published report.");
    }

    private async Task<StoredDocumentEditor> SeedAsync(string name)
    {
        Skip.If(server.SkipReason is not null, server.SkipReason ?? string.Empty);
        var editor = StoredDocumentEditors.Create(name);
        await editor.SeedAsync(server);
        return editor;
    }

    private static JsonDifference[] UnexpectedDifferences(StoredDocumentEditor editor, JsonNode before, JsonNode after) =>
        [.. JsonDifference.Between(before, after)
            .Where(difference => editor.AllowedDifferences.All(allowed => allowed.Path != difference.Path))];
}
