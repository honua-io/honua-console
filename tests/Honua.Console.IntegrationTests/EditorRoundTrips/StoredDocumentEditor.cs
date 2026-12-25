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

    public abstract IReadOnlyList<string> PathsTheChangeTouches { get; }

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

    public void VisitEveryMode(IRenderedComponent<IComponent> page) => page.Use(() => ShowEveryMode(page));

    protected virtual void ShowEveryMode(IRenderedComponent<IComponent> page)
    {
    }

    protected abstract void ChangeOneControl(IRenderedComponent<IComponent> page);

    public void Change(IRenderedComponent<IComponent> page) => page.Use(() => ChangeOneControl(page));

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

    protected abstract Task SeedAsync();

    protected virtual void PressSave(IRenderedComponent<IComponent> page) => page.Press(SaveButton);

    protected abstract IRenderedComponent<IComponent> Render(LiveConsole console);

    protected static void AcceptConfirmation(IRenderedComponent<IComponent> page) =>
        page.Press("[data-console-confirm-accept]");

    protected static IReadOnlyList<PageWrite> Writes<TComponent>(params string[] operations) =>
        [.. operations.Select(operation => new PageWrite(typeof(TComponent).Name, operation))];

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
