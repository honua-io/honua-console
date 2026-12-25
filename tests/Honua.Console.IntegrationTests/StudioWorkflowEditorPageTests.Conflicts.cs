using Bunit;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;

namespace Honua.Console.IntegrationTests;

public sealed partial class StudioWorkflowEditorPageTests
{
    private static readonly DateTimeOffset StoredAt = new(2026, 3, 4, 5, 6, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("Save draft")]
    [InlineData("Run once")]
    [InlineData("Publish")]
    public async Task ChangedStoredWorkflow_CanBeReplacedAfterAQuestion(string command)
    {
        var client = new RecordingWorkflowPackageClient { SaveHandler = RefuseUntilAccepted(StoredAt) };
        using var ctx = EditorContext(client);
        var page = ctx.Render<StudioWorkflowEditorPage>(p => p.Add(x => x.DraftId, "current"));
        TitleInput(page).Input("Edited here");

        await FindButton(page, command).ClickAsync(new());

        var alert = page.Find("[data-workflow-operation-issue]");
        Assert.Equal(
            ("alert", $"{command} was not confirmed. The stored workflow has changed. Your edits are still on this page."),
            (alert.GetAttribute("role"), alert.TextContent));
        Assert.Equal(
            "Reloading the page opens the stored workflow and discards your edits.",
            page.Find("[data-workflow-save-conflict] p").TextContent);
        await FindButton(page, "Replace the stored workflow").ClickAsync(new());
        Assert.Equal(
            $"This overwrites the stored workflow \"Saved elsewhere\", last saved {ConsoleTimestampFormatter.FormatDateTime(StoredAt)}, with the workflow on this page.",
            page.Find(".console-confirm-body").TextContent);
        Assert.Equal(1, client.SaveCalls);

        await page.Find("[data-console-confirm-accept]").ClickAsync(new());

        Assert.Equal((2, 0), (client.SaveCalls, client.DryRunCalls + client.PublishCalls));
        Assert.Equal("Edited here", TitleInput(page).GetAttribute("value"));
        Assert.False(page.FindComponent<UnsavedChangesGuard>().Instance.IsDirty);
        Assert.Empty(page.FindAll("[data-workflow-operation-issue], [data-workflow-save-conflict], [data-console-confirm]"));
    }

    [Fact]
    public async Task ChangedStoredWorkflow_KeepingIt_SavesNothingAndKeepsTheEdits()
    {
        var client = new RecordingWorkflowPackageClient { SaveHandler = RefuseUntilAccepted(StoredAt) };
        using var ctx = EditorContext(client);
        var page = ctx.Render<StudioWorkflowEditorPage>(p => p.Add(x => x.DraftId, "current"));
        TitleInput(page).Input("Edited here");
        await FindButton(page, "Save draft").ClickAsync(new());
        await FindButton(page, "Replace the stored workflow").ClickAsync(new());

        await FindButton(page, "Keep stored workflow").ClickAsync(new());

        Assert.Equal(1, client.SaveCalls);
        Assert.Equal("Edited here", TitleInput(page).GetAttribute("value"));
        Assert.Single(page.FindAll("[data-workflow-save-conflict]"));
    }

    [Fact]
    public async Task ChangedStoredWorkflow_ThatChangesAgain_IsAskedAboutAgain()
    {
        var latest = StoredAt;
        var client = new RecordingWorkflowPackageClient { SaveHandler = draft => RefuseUntilAccepted(latest)(draft) };
        using var ctx = EditorContext(client);
        var page = ctx.Render<StudioWorkflowEditorPage>(p => p.Add(x => x.DraftId, "current"));
        TitleInput(page).Input("Edited here");
        await FindButton(page, "Save draft").ClickAsync(new());
        await FindButton(page, "Replace the stored workflow").ClickAsync(new());
        latest = StoredAt.AddHours(1);

        await page.Find("[data-console-confirm-accept]").ClickAsync(new());

        Assert.True(page.FindComponent<UnsavedChangesGuard>().Instance.IsDirty);
        await FindButton(page, "Replace the stored workflow").ClickAsync(new());
        Assert.Contains(ConsoleTimestampFormatter.FormatDateTime(latest), page.Find(".console-confirm-body").TextContent, StringComparison.Ordinal);
    }

    private static Func<StudioWorkflowPackageDraft, Task<StudioWorkflowSaveResult>> RefuseUntilAccepted(DateTimeOffset storedAt) =>
        draft => Task.FromResult(draft.UpdatedAt == storedAt
            ? new StudioWorkflowSaveResult { ContentItemId = "current", VersionId = "v2" }
            : new StudioWorkflowSaveResult { Conflict = new StudioWorkflowSaveConflict("Saved elsewhere", storedAt, "The stored workflow has changed.") });
}
