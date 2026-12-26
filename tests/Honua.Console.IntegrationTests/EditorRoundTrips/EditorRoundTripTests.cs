using System.Text.Json.Nodes;
using AngleSharp.Dom;
using Bunit;

namespace Honua.Console.IntegrationTests.EditorRoundTrips;

[Collection(EditorRoundTripCollection.Name)]
public sealed class EditorRoundTripTests(EditorRoundTripFixture server)
{
    public static TheoryData<string> Editors =>
        [.. StoredDocumentEditors.All.Select(editor => editor.Name)];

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

        Assert.Empty(editor.UnexpectedAfterAnUnchangedSave(stored, await editor.ReadAsync()));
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
        editor.ChangeOneControl(page);
        var outcome = editor.Save(console, page);

        var differences = editor.UnexpectedAfterTheChange(stored, await editor.ReadAsync());
        Assert.True(
            differences.Count == 0,
            $"The outcome was {outcome}. Expected -> stored:\n{string.Join("\n", differences)}\nThe page shows: {page.ShownText()}");
        Assert.Equal(editor.OutcomeOfTheChange, outcome);
    }

    [SkippableFact]
    public async Task AnInvalidCustomFieldEntry_IsRefusedAndTheStoredValueStays()
    {
        var editor = (LayerDiscoveryEditor)await SeedAsync(new LayerDiscoveryEditor().Name);
        var stored = await editor.ReadAsync();
        using var console = new LiveConsole(server, "review_year");

        var page = editor.Open(console);
        page.Use("[data-discovery-custom='review_year']", control => control.Change(string.Empty));

        Assert.Equal(SaveOutcome.Refused, editor.Save(console, page));
        Assert.Empty(JsonDifference.Between(stored, await editor.ReadAsync()));
    }

    [SkippableFact]
    public async Task AForm_OffersTheFieldsOfTheLayerItNames()
    {
        Skip.If(server.SkipReason is not null, server.SkipReason ?? string.Empty);
        var formId = await FormEditor.CreateAsync(server, SeededLayer.InspectionsIndexInService);
        using var console = new LiveConsole(server);

        var page = FormEditor.Open(console, formId);
        page.Press("[data-palette-tab='layer']");
        page.Await("[data-layer-column]");

        var offered = page.FindAll("[data-layer-column]").Select(column => column.GetAttribute("data-layer-column")).ToArray();
        Assert.Contains("result", offered);
        Assert.DoesNotContain("floors", offered);
    }

    private async Task<StoredDocumentEditor> SeedAsync(string name)
    {
        Skip.If(server.SkipReason is not null, server.SkipReason ?? string.Empty);
        var editor = StoredDocumentEditors.Create(name);
        await editor.SeedAsync(server);
        return editor;
    }
}
