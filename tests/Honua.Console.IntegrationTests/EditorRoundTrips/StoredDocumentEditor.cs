using System.Text.Json.Nodes;
using AngleSharp.Dom;
using Bunit;
using Bunit.Extensions.WaitForHelpers;
using Bunit.Rendering;
using Microsoft.AspNetCore.Components;

namespace Honua.Console.IntegrationTests.EditorRoundTrips;

internal enum SaveOutcome { Saved, NothingToSave, Refused }

internal sealed record AllowedDifference(string Path, string Reason);

// One editor of a stored document: how to seed it, open it, save it and read it back.
internal abstract class StoredDocumentEditor
{
    protected static readonly TimeSpan Patience = TimeSpan.FromSeconds(15);

    public abstract string Name { get; }

    public abstract IReadOnlyList<PageWrite> Covers { get; }

    public virtual IReadOnlyList<AllowedDifference> AllowedDifferences => [];

    public abstract IReadOnlyList<string> PathsTheChangeTouches { get; }

    public virtual SaveOutcome OutcomeOfTheChange => SaveOutcome.Saved;

    protected abstract string SaveButton { get; }

    protected virtual string? RefusalMessage => null;

    protected virtual string? NothingToSaveMessage => null;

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
        try
        {
            page.WaitForElement(SaveButton, Patience);
        }
        catch (WaitForFailedException)
        {
            Assert.Fail($"The page does not offer {SaveButton}. It shows: {string.Join(' ', page.Nodes.Select(node => node.TextContent.Trim()))}");
        }

        return page;
    }

    public virtual void VisitEveryMode(IRenderedComponent<IComponent> page)
    {
    }

    protected abstract void ChangeOneControl(IRenderedComponent<IComponent> page);

    // A page can still be drawing when it is used; an event sent to an old drawing is tried again.
    public void Change(IRenderedComponent<IComponent> page)
    {
        var deadline = DateTimeOffset.UtcNow + Patience;
        while (true)
        {
            try
            {
                ChangeOneControl(page);
                return;
            }
            catch (UnknownEventHandlerIdException) when (DateTimeOffset.UtcNow < deadline)
            {
                Thread.Sleep(50);
            }
        }
    }

    public SaveOutcome Save(LiveConsole console, IRenderedComponent<IComponent> page)
    {
        if (page.Find(SaveButton).IsDisabled())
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

    protected virtual void PressSave(IRenderedComponent<IComponent> page) => page.Find(SaveButton).Click();

    protected abstract IRenderedComponent<IComponent> Render(LiveConsole console);

    protected static void AcceptConfirmation(IRenderedComponent<IComponent> page) =>
        page.WaitForElement("[data-console-confirm-accept]", Patience).Click();

    protected static IReadOnlyList<PageWrite> Writes<TComponent>(params string[] operations) =>
        [.. operations.Select(operation => new PageWrite(typeof(TComponent).Name, operation))];

    private SaveOutcome? OutcomeOf(LiveConsole console, IRenderedComponent<IComponent> page) =>
        !console.Writes.IsEmpty ? SaveOutcome.Saved
        : Shows(page, RefusalMessage) ? SaveOutcome.Refused
        : Shows(page, NothingToSaveMessage) ? SaveOutcome.NothingToSave
        : null;

    private bool IsSaving(IRenderedComponent<IComponent> page) =>
        page.FindAll(SaveButton) is [var button] && button.TextContent.Contains("Saving", StringComparison.Ordinal);

    private static bool Shows(IRenderedComponent<IComponent> page, string? selector) =>
        selector is not null && page.FindAll(selector).Count > 0;
}
