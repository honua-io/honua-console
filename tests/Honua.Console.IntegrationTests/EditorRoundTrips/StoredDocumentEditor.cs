using System.Text.Json.Nodes;
using Bunit;
using Microsoft.AspNetCore.Components;

namespace Honua.Console.IntegrationTests.EditorRoundTrips;

internal enum SaveOutcome { Saved, NothingToSave, Refused }

internal sealed record AllowedDifference(string Path, string Reason);

// One editor of a stored document: how to seed it, open it, save it and read it back.
internal abstract class StoredDocumentEditor
{
    protected static TimeSpan Patience => LivePage.Patience;

    public abstract string Name { get; }

    public abstract IReadOnlyList<PageWrite> Covers { get; }

    public virtual IReadOnlyList<AllowedDifference> AllowedDifferences => [];

    public virtual SaveOutcome OutcomeOfAnUnchangedSave => SaveOutcome.Saved;

    public virtual SaveOutcome OutcomeOfTheChange => SaveOutcome.Saved;

    protected abstract string SaveButton { get; }

    // Other writes, such as a check of the draft, do not count as the save.
    protected abstract IReadOnlyList<string> IdsInTheSavePath { get; }

    protected virtual string? RefusalMessage => null;

    protected virtual string? NothingToSaveMessage => null;

    protected virtual string? NothingToSaveText => null;

    protected EditorRoundTripFixture Server { get; private set; } = null!;

    public Task SeedAsync(EditorRoundTripFixture server)
    {
        Server = server;
        return SeedAsync();
    }

    public abstract Task<JsonNode> ReadAsync();

    public IRenderedComponent<IComponent> Open(LiveConsole console)
    {
        var page = Render(console);
        page.Await(SaveButton);
        return page;
    }

    public virtual void VisitEveryMode(IRenderedComponent<IComponent> page)
    {
    }

    public abstract void ChangeOneControl(IRenderedComponent<IComponent> page);

    public IReadOnlyList<JsonDifference> UnexpectedAfterAnUnchangedSave(JsonNode before, JsonNode after)
    {
        var expected = before.DeepClone();
        if (OutcomeOfAnUnchangedSave is SaveOutcome.Saved)
        {
            ExpectEverySave(expected);
        }

        return DifferencesNotAllowed(expected, after);
    }

    public IReadOnlyList<JsonDifference> UnexpectedAfterTheChange(JsonNode before, JsonNode after)
    {
        var expected = before.DeepClone();
        ExpectEverySave(expected);
        ExpectTheChange(expected);
        return DifferencesNotAllowed(expected, after);
    }

    public SaveOutcome Save(LiveConsole console, IRenderedComponent<IComponent> page)
    {
        if (!page.Enables(SaveButton))
        {
            return SaveOutcome.NothingToSave;
        }

        console.Writes.Clear();
        PressSave(page);
        SaveOutcome? outcome = null;
        page.WaitForState(() => (outcome = OutcomeOf(console, page)) is not null, Patience);
        if (outcome is SaveOutcome.Saved)
        {
            page.WaitForState(() => !IsSaving(page), Patience);
            Assert.All(console.Writes, write => Assert.True(write.Accepted, write.ToString()));
        }

        return outcome!.Value;
    }

    // Writes into the document what every save of this editor stores besides the changed value.
    protected virtual void ExpectEverySave(JsonNode document)
    {
    }

    // Writes into the document what the save stores after ChangeOneControl. A refused save stores nothing.
    protected virtual void ExpectTheChange(JsonNode document)
    {
    }

    protected static void RemoveEntry(JsonNode list, string entry) =>
        list.AsArray().Remove(list.AsArray().Single(item => (string?)item == entry));

    protected abstract Task SeedAsync();

    protected virtual void PressSave(IRenderedComponent<IComponent> page) => page.Press(SaveButton);

    protected abstract IRenderedComponent<IComponent> Render(LiveConsole console);

    protected static void AcceptConfirmation(IRenderedComponent<IComponent> page) =>
        page.Press("[data-console-confirm-accept]");

    protected static IReadOnlyList<PageWrite> Writes<TComponent>(params string[] operations) =>
        [.. operations.Select(operation => new PageWrite(typeof(TComponent).Name, operation))];

    private IReadOnlyList<JsonDifference> DifferencesNotAllowed(JsonNode expected, JsonNode after) =>
        [.. JsonDifference.Between(expected, after)
            .Where(difference => difference.IsRemoval || AllowedDifferences.All(allowed => allowed.Path != difference.Path))];

    private SaveOutcome? OutcomeOf(LiveConsole console, IRenderedComponent<IComponent> page) =>
        console.Writes.Any(IsTheSave) ? SaveOutcome.Saved
        : Shows(page, RefusalMessage) ? SaveOutcome.Refused
        : Shows(page, NothingToSaveMessage, NothingToSaveText) ? SaveOutcome.NothingToSave
        : null;

    private bool IsTheSave(SentWrite write) =>
        write.Target.AbsolutePath.Split('/').Intersect(IdsInTheSavePath).Any();

    private bool IsSaving(IRenderedComponent<IComponent> page) =>
        page.FindAll(SaveButton) is [var button] && button.TextContent.Contains("Saving", StringComparison.Ordinal);

    private static bool Shows(IRenderedComponent<IComponent> page, string? selector, string? text = null) =>
        selector is not null && page.FindAll(selector).Any(element => text is null || element.TextContent.Trim() == text);
}
