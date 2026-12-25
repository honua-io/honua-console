using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;

namespace Honua.Console.IntegrationTests;

public sealed partial class StudioWorkflowEditorPageTests
{
    private static readonly StudioWorkflowBindingState ServerDown = new("Studio workflow", "Unavailable", "PUT", "The server did not answer.");

    [Theory]
    [InlineData("Save draft")]
    [InlineData("Run once")]
    [InlineData("Publish")]
    public async Task FailedSave_KeepsTheEditorAndTheEditsUntilTheNextAttempt(string command)
    {
        var client = new RecordingWorkflowPackageClient { SaveIssue = ServerDown };
        using var ctx = EditorContext(client);
        var page = ctx.Render<StudioWorkflowEditorPage>(p => p.Add(x => x.DraftId, "current"));
        TitleInput(page).Input("Unsaved title");

        await FindButton(page, command).ClickAsync(new());

        Assert.Equal(
            $"{command} was not confirmed. The server did not answer. Your edits are still on this page.",
            page.Find("[data-workflow-operation-issue]").TextContent);
        Assert.Equal("Unsaved title", TitleInput(page).GetAttribute("value"));
        Assert.True(page.FindComponent<UnsavedChangesGuard>().Instance.IsDirty);
        Assert.Equal(0, client.DryRunCalls + client.PublishCalls);

        client.SaveIssue = null;
        await FindButton(page, "Save draft").ClickAsync(new());

        Assert.Empty(page.FindAll("[data-workflow-operation-issue]"));
    }

    [Theory]
    [InlineData("Run once")]
    [InlineData("Publish")]
    public async Task FailedRunOrPublish_KeepsTheEditor(string command)
    {
        var client = new RecordingWorkflowPackageClient
        {
            SaveHandler = _ => Task.FromResult(new StudioWorkflowSaveResult { ContentItemId = "current", VersionId = "v2" }),
            PendingRun = Task.FromResult(new StudioWorkflowDryRunResult { Status = "blocked", BindingState = ServerDown }),
            PendingPublish = Task.FromResult(new StudioWorkflowPublishResult { Status = "blocked", BindingState = ServerDown })
        };
        using var ctx = EditorContext(client);
        var page = ctx.Render<StudioWorkflowEditorPage>(p => p.Add(x => x.DraftId, "current"));
        TitleInput(page).Input("New title");

        await FindButton(page, command).ClickAsync(new());

        Assert.Equal(1, client.DryRunCalls + client.PublishCalls);
        Assert.Equal(
            $"{command} was not confirmed. The server did not answer. Your edits are still on this page.",
            page.Find("[data-workflow-operation-issue]").TextContent);
        Assert.Equal("New title", TitleInput(page).GetAttribute("value"));
    }

    [Fact]
    public async Task PublishingWithoutAnAddress_ShowsTheEndpointOfTheServer()
    {
        const string endpoint = "/api/v1/console/workflow-publications/pub-1/runs";
        var client = new RecordingWorkflowPackageClient
        {
            PendingPublish = Task.FromResult(new StudioWorkflowPublishResult { Status = "published", InvocationEndpoint = endpoint })
        };
        using var ctx = EditorContext(client);
        var page = ctx.Render<StudioWorkflowEditorPage>(p => p.Add(x => x.DraftId, "current"));

        await FindButton(page, "Publish").ClickAsync(new());

        Assert.Equal(1, client.PublishCalls);
        Assert.Contains(page.FindAll("dd"), value => value.TextContent == endpoint);
    }

    [Fact]
    public void StepsWithDifferentRetries_AreListedAndCannotBeOverwritten()
    {
        var client = new RecordingWorkflowPackageClient();
        client.Draft.Nodes.Add(new StudioWorkflowNode { Id = "load", Label = "Load", RetryPolicy = new StepRetryPolicy { MaxAttempts = 3, InitialDelaySeconds = 20 } });
        client.Draft.Nodes.Add(new StudioWorkflowNode { Id = "check", Label = "Check", RetryPolicy = new StepRetryPolicy { MaxAttempts = 3, InitialDelaySeconds = 20, BackoffMultiplier = 1.5, MaxDelaySeconds = 60 } });
        client.Draft.Nodes.Add(new StudioWorkflowNode { Id = "once", Label = "Once", RetryPolicy = new StepRetryPolicy { MaxAttempts = 1, InitialDelaySeconds = 0 } });
        client.Draft.Nodes.Add(new StudioWorkflowNode { Id = "write", Label = "Write" });
        using var ctx = EditorContext(client);
        var page = ctx.Render<StudioWorkflowEditorPage>(p => p.Add(x => x.DraftId, RecordingWorkflowPackageClient.PackageId));

        var panel = page.Find("[aria-label='Retry and failure behavior']");

        Assert.Empty(panel.QuerySelectorAll("input, button"));
        Assert.Equal("console-muted", panel.QuerySelector("[data-workflow-mixed-retries]")!.ClassName);
        Assert.Equal(
            "The steps have different retry settings. This page keeps them and cannot change them.",
            panel.QuerySelector("[data-workflow-mixed-retries]")!.TextContent);
        Assert.Equal(
            [
                "Load: 3 attempts, first retry after 20 s, then 2 times the last delay, at most 300 s",
                "Check: 3 attempts, first retry after 20 s, then 1.5 times the last delay, at most 60 s",
                "Once: 1 attempt, first retry after 0 s, then 2 times the last delay, at most 300 s",
                "Write: no retry settings"
            ],
            panel.QuerySelectorAll("li").Select(item => $"{item.QuerySelector("span")!.TextContent}: {item.QuerySelector("strong")!.TextContent}"));
    }

    [Theory]
    [InlineData(new[] { "load", "write" }, new string[0])]
    [InlineData(new[] { "load" }, new[] { "The steps have different retry settings. This page keeps them." })]
    public void RetrySettingsWithOneAttempt_CanBeRemovedFromAllSteps(string[] stepsWithSettings, string[] mixedText)
    {
        var once = new StepRetryPolicy { MaxAttempts = 1, InitialDelaySeconds = 0 };
        var client = new RecordingWorkflowPackageClient();
        client.Draft.Nodes.Add(new StudioWorkflowNode { Id = "load", Label = "Load", RetryPolicy = once });
        client.Draft.Nodes.Add(new StudioWorkflowNode { Id = "write", Label = "Write", RetryPolicy = stepsWithSettings.Contains("write") ? once : null });
        using var ctx = EditorContext(client);
        var page = ctx.Render<StudioWorkflowEditorPage>(p => p.Add(x => x.DraftId, RecordingWorkflowPackageClient.PackageId));
        Assert.Single(page.FindAll("[data-workflow-mode-conflict]"));
        Assert.Equal("The stored retry settings allow 1 attempt, so no step is retried.", page.Find("[data-workflow-unused-retries] p").TextContent);
        Assert.Equal(mixedText, page.FindAll("[data-workflow-mixed-retries]").Select(text => text.TextContent));

        FindButton(page, "Remove retry settings").Click();

        Assert.All(client.Draft.Nodes, node => Assert.Null(node.RetryPolicy));
        Assert.Empty(page.FindAll("[data-workflow-mode-conflict], [data-workflow-unused-retries], [data-workflow-mixed-retries]"));
        Assert.Equal("No step has retry settings.", page.Find("[data-workflow-no-retries]").TextContent);
        Assert.True(page.FindComponent<UnsavedChangesGuard>().Instance.IsDirty);
    }

    [Fact]
    public void LongerBackoffThanTheLongestDelay_SaysWhatItRaises()
    {
        var stored = new StepRetryPolicy { MaxAttempts = 3, InitialDelaySeconds = 5, MaxDelaySeconds = 30 };
        var client = new RecordingWorkflowPackageClient();
        client.Draft.RetryPolicy = new StudioWorkflowRetryPolicy { MaxAttempts = 3, BackoffSeconds = 5 };
        client.Draft.Nodes.Add(new StudioWorkflowNode { Id = "load", Label = "Load", RetryPolicy = stored });
        client.Draft.StoredRetryPolicy = stored;
        using var ctx = EditorContext(client);
        var page = ctx.Render<StudioWorkflowEditorPage>(p => p.Add(x => x.DraftId, RecordingWorkflowPackageClient.PackageId));
        Assert.Empty(page.FindAll("[data-workflow-raised-delay]"));

        page.FindAll("[aria-label='Retry and failure behavior'] input")[1].Change(45);

        Assert.Equal(
            "The longest delay between attempts was 30 s. It is raised to 45 s to allow this backoff.",
            page.Find("[data-workflow-raised-delay]").TextContent);
        Assert.Equal(45, client.Draft.Nodes[0].RetryPolicy!.MaxDelaySeconds);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public void AddedStep_GetsTheRetriesTheOtherStepsHave(int attempts)
    {
        var policy = attempts == 1 ? null : new StepRetryPolicy { MaxAttempts = attempts, InitialDelaySeconds = 9, BackoffMultiplier = 3 };
        var client = new RecordingWorkflowPackageClient
        {
            NodeDefinitions = [new() { Type = "write", Label = "Write", Category = StudioWorkflowContractValues.NodeCategorySink, InputPorts = ["layerId"] }]
        };
        client.Draft.Nodes.Add(new StudioWorkflowNode { Id = "load", Label = "Load", OutputPorts = ["FeatureLayer"], RetryPolicy = policy });
        using var ctx = EditorContext(client);
        var page = ctx.Render<StudioWorkflowEditorPage>(p => p.Add(x => x.DraftId, RecordingWorkflowPackageClient.PackageId));
        Assert.Equal(policy is null ? 0 : 1, page.FindAll("[data-workflow-mode-conflict]").Count);

        page.Find(".workflow-palette-item").Click();

        Assert.Equal([policy, policy], client.Draft.Nodes.Select(node => node.RetryPolicy));
        Assert.NotEmpty(page.FindAll("[data-workflow-mode-conflict]"));
    }

    [Fact]
    public void FirstStep_GetsTheAttemptsSetBeforeIt()
    {
        var client = new RecordingWorkflowPackageClient
        {
            NodeDefinitions = [new() { Type = "load", Label = "Load", Category = StudioWorkflowContractValues.NodeCategorySource }]
        };
        using var ctx = EditorContext(client);
        var page = ctx.Render<StudioWorkflowEditorPage>(p => p.Add(x => x.DraftId, RecordingWorkflowPackageClient.PackageId));
        page.Find("[aria-label='Retry and failure behavior'] input").Change(4);

        page.Find(".workflow-palette-item").Click();

        Assert.Equal(4, Assert.Single(client.Draft.Nodes).RetryPolicy!.MaxAttempts);
    }
}
