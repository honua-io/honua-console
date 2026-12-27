using Bunit;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed class OperateEventsPageRenderTests
{
    [Fact]
    public async Task JobQueryPreservesOrderedRunEvidence()
    {
        using var context = CreateContext(ConsolePresentationMode.V4);
        var client = InMemoryStudioWorkflowPackageClient.CreateSeeded();
        var draft = await client.GetDraftAsync(InMemoryStudioWorkflowPackageClient.SeedDraftId);
        var run = await client.DryRunAsync(draft!);
        var evidence = await client.GetJobEvidenceAsync(run.JobId!);
        context.Services.AddSingleton<IStudioWorkflowPackageClient>(client);
        context.Services.GetRequiredService<NavigationManager>().NavigateTo($"/operate/events?jobId={run.JobId}");

        var registry = context.Services.GetRequiredService<ConsoleAgentContextRegistry>();
        var page = context.Render<OperateEventsPage>();

        AssertPresentation(page, ConsolePresentationMode.V4);
        Assert.Equal(run.JobId, page.Find("h2").TextContent);
        Assert.Equal(run.Status, page.Find(".console-status").TextContent);
        Assert.Equal(run.Logs, page.FindAll(".console-event-list strong").Select(node => node.TextContent));
        Assert.All(page.FindAll(".console-event-list small"), node => Assert.Equal(evidence!.VersionId, node.TextContent));
        Assert.All(page.FindAll(".console-event-list span"), node => Assert.Equal(evidence!.CreatedAt.ToString("HH:mm:ss"), node.TextContent));
        Assert.Empty(page.FindAll("[data-events-dead-end]"));
        CatalogAdminPreview.CaptureV4("events-run", page.Markup);
        Assert.Equal("/operate/events", registry.Current.Route);
        var selected = Assert.Single(registry.Current.Selection);
        Assert.Equal(ConsoleAgentEntityKind.Job, selected.Kind);
        Assert.Equal(run.JobId, selected.Id);
        Assert.Equal(selected, Assert.Single(registry.Current.Entities));
        await context.DisposeComponentsAsync();
        Assert.Empty(registry.Current.Entities);
        Assert.Empty(registry.Current.Selection);
    }

    [Theory]
    [InlineData(ConsolePresentationMode.V4, "/operate/events")]
    [InlineData(ConsolePresentationMode.V4, "/operate/events?jobId=missing-job")]
    public void MissingRunPreservesDiagnosticsAndJobsExit(ConsolePresentationMode presentation, string path)
    {
        using var context = CreateContext(presentation);
        context.Services.AddSingleton<IStudioWorkflowPackageClient>(InMemoryStudioWorkflowPackageClient.CreateSeeded());
        context.Services.GetRequiredService<NavigationManager>().NavigateTo(path);

        var page = context.Render<OperateEventsPage>();

        AssertPresentation(page, presentation);
        Assert.Single(page.FindAll("[data-events-dead-end]"));
        Assert.Equal("/operate/observability", page.Find("[data-events-exit-jobs]").GetAttribute("href"));
        Assert.Empty(page.FindAll(".console-event-list"));
        Assert.Contains("GET /api/v1/admin/jobs/{jobId}", page.Markup, StringComparison.Ordinal);
        if (path.Contains("jobId=missing-job", StringComparison.Ordinal))
        {
            Assert.Contains("No event evidence found for missing-job", page.Find("h2").TextContent, StringComparison.Ordinal);
            Assert.DoesNotContain("Open this from a workflow run", page.Markup, StringComparison.Ordinal);
        }
        else
        {
            Assert.Contains("Open this from a workflow run", page.Find("h2").TextContent, StringComparison.Ordinal);
        }
        if (presentation == ConsolePresentationMode.V4) CatalogAdminPreview.CaptureV4("events-missing", page.Markup);
    }

    [Fact]
    public void FailedEvidenceReadShowsErrorAlertInsteadOfDirectVisitPrompt()
    {
        using var context = CreateContext(ConsolePresentationMode.V4);
        context.Services.AddSingleton<IStudioWorkflowPackageClient>(new ThrowingJobEvidenceClient());
        context.Services.GetRequiredService<NavigationManager>().NavigateTo("/operate/events?jobId=broken-job");

        var page = context.Render<OperateEventsPage>();

        var alert = page.Find("[data-events-read-error]");
        Assert.Equal("alert", alert.GetAttribute("role"));
        Assert.Contains("Could not load event evidence for broken-job", alert.QuerySelector("h2")!.TextContent, StringComparison.Ordinal);
        Assert.DoesNotContain("Open this from a workflow run", page.Markup, StringComparison.Ordinal);
        Assert.Equal("/operate/observability", page.Find("[data-events-exit-jobs]").GetAttribute("href"));
    }

    private sealed class ThrowingJobEvidenceClient : IStudioWorkflowPackageClient
    {
        public Task<StudioWorkflowJobEvidence?> GetJobEvidenceAsync(string jobId, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Evidence read failed");
        public Task<StudioWorkflowEditorContext> OpenEditorAsync(string? draftId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<IReadOnlyList<StudioWorkflowDraftSummary>> ListDraftsAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<IReadOnlyList<StudioWorkflowNodeDefinition>> ListNodeDefinitionsAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<StudioWorkflowPackageDraft> CreateDraftAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<StudioWorkflowPackageDraft?> GetDraftAsync(string draftId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<StudioWorkflowSaveResult> SaveVersionAsync(StudioWorkflowPackageDraft draft, string changeNote, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<StudioWorkflowDryRunResult> DryRunAsync(StudioWorkflowPackageDraft draft, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<StudioWorkflowPublishResult> PublishAsync(StudioWorkflowPackageDraft draft, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<StudioWorkflowRunHistory> ListRunHistoryAsync(string contentItemId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<StudioWorkflowBindingState?> ChangePublicationAsync(StudioWorkflowPublicationChange change, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    private static BunitContext CreateContext(ConsolePresentationMode presentation)
    {
        var context = new BunitContext();
        context.Services.AddSingleton(new ConsoleAgentContextRegistry());
        context.Services.AddSingleton(new ConsoleV4Options { Enabled = presentation == ConsolePresentationMode.V4 });
        return context;
    }

    private static void AssertPresentation(IRenderedComponent<OperateEventsPage> page, ConsolePresentationMode presentation)
    {
        Assert.Equal(presentation == ConsolePresentationMode.V4 ? "Workflow events" : "Workflow Event Evidence", Assert.Single(page.FindAll("h1")).TextContent);
        Assert.Equal(presentation == ConsolePresentationMode.V4 ? 1 : 0, page.FindAll(".console-page-heading-v4").Count);
    }
}
