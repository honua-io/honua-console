using Bunit;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

// Nesting the detail inside the populated-list branch swallows a deep link, including a job loaded by its own detail read.
public sealed class OperateObservabilityPageRenderTests
{
    [Theory]
    [InlineData(ConsolePresentationMode.Legacy)]
    [InlineData(ConsolePresentationMode.V4)]
    public async Task AgentContextTracksAppliedFiltersAndRouteJobWithoutDraftValues(ConsolePresentationMode mode)
    {
        using var context = new BunitContext();
        var registry = new ConsoleAgentContextRegistry();
        context.Services.AddSingleton(registry);
        context.Services.AddSingleton(new ConsoleV4Options { Enabled = mode == ConsolePresentationMode.V4 });
        context.Services.AddSingleton(ConsoleCapabilityTestManifest.All);
        context.Services.AddSingleton<IConsoleOperateObservabilityClient>(new StubOperateClient());
        context.Services.AddSingleton<IStudioWorkflowPackageClient>(new UnsupportedStudioWorkflowPackageClient());
        context.Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>()
            .NavigateTo("/operate/jobs/job-first?token=private-content");
        var page = context.Render<OperateObservabilityPage>(parameters => parameters.Add(p => p.SelectedJobRunId, "job-first"));

        if (mode == ConsolePresentationMode.Legacy)
        {
            Assert.Equal(0, registry.Current.Generation);
            return;
        }
        page.WaitForAssertion(() => Assert.Equal("job-first", Assert.Single(registry.Current.Selection).Id));
        Assert.Equal(ConsoleAgentEntityKind.Job, Assert.Single(registry.Current.Entities).Kind);
        Assert.Equal("/operate/jobs/job-first", registry.Current.Route);
        var filters = page.Find("form[aria-label='Operate evidence filters']");
        filters.QuerySelectorAll("label").Single(label => label.QuerySelector("span")?.TextContent == "Event type")
            .QuerySelector("select")!.Change("release");
        filters.QuerySelector("input")!.Input("corr-applied");
        Assert.Equal(string.Empty, registry.Current.Filters["correlationId"]);
        filters.Submit();
        page.WaitForAssertion(() => Assert.Equal("corr-applied", registry.Current.Filters["correlationId"]));
        Assert.Equal("release", registry.Current.Filters["eventType"]);
        page.Render(parameters => parameters.Add(p => p.SelectedJobRunId, "job-next"));
        page.WaitForAssertion(() => Assert.Equal("job-next", Assert.Single(registry.Current.Selection).Id));
        await context.DisposeComponentsAsync();
        Assert.Empty(registry.Current.Selection);
        Assert.Empty(registry.Current.Filters);
    }

    [Fact]
    public async Task AgentContextFollowsTheVisibleJob()
    {
        using var emptyContext = new BunitContext();
        var emptyRegistry = new ConsoleAgentContextRegistry();
        emptyContext.Services.AddSingleton(emptyRegistry);
        emptyContext.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        emptyContext.Services.AddSingleton(ConsoleCapabilityTestManifest.All);
        emptyContext.Services.AddSingleton<IConsoleOperateObservabilityClient>(new StubOperateClient());
        var emptyPage = emptyContext.Render<OperateObservabilityPage>();
        emptyPage.WaitForAssertion(() => Assert.Contains("No jobs", emptyPage.Markup, StringComparison.Ordinal));
        Assert.Empty(emptyRegistry.Current.Entities);
        Assert.Empty(emptyRegistry.Current.Selection);
        await emptyContext.DisposeComponentsAsync();

        using var context = new BunitContext();
        var registry = new ConsoleAgentContextRegistry();
        context.Services.AddSingleton(registry);
        context.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        context.Services.AddSingleton(ConsoleCapabilityTestManifest.All);
        context.Services.AddSingleton<IConsoleOperateObservabilityClient>(new StubOperateClient
        {
            Jobs = OperateSectionResult<IReadOnlyList<OperateJobRun>>.Allowed([BuildJob("default-job")])
        });
        var page = context.Render<OperateObservabilityPage>();
        page.WaitForAssertion(() => Assert.Equal("default-job", Assert.Single(registry.Current.Selection).Id));
        Assert.Equal(ConsoleAgentEntityKind.Job, Assert.Single(registry.Current.Entities).Kind);
        Assert.Contains("operate-selected-row", page.Markup, StringComparison.Ordinal);
        await context.DisposeComponentsAsync();
        Assert.Empty(registry.Current.Selection);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EventTimeline_PreservesDeduplicationAndSelectedEventEvidence(bool v4Enabled)
    {
        // Live-length ids (W3C traceparent correlations, 32-character job runs) so the Activity
        // preview proves the phone-width layout keeps them inside the viewport.
        var first = BuildEvent("evt-first", "First event", "00-6a559a1ccf9e3d173055c713cb153c14-fcdcdd227289e2b5-02");
        var selected = BuildEvent("evt-selected", "Selected event", "00-e288af5a740e6c3560791fca26802ff3-3937449f00401fcd-02");
        using var context = new BunitContext();
        context.Services.AddSingleton(new ConsoleV4Options { Enabled = v4Enabled });
        context.Services.AddSingleton(ConsoleCapabilityTestManifest.All);
        context.Services.AddSingleton<IConsoleOperateObservabilityClient>(new StubOperateClient
        {
            Events = OperateSectionResult<IReadOnlyList<OperateEventRow>>.Allowed([first, selected, selected]),
            Jobs = OperateSectionResult<IReadOnlyList<OperateJobRun>>.Allowed([BuildJob("38c955e23d90485d85d49063de02bd81")]),
        });

        var page = context.Render<OperateObservabilityPage>(parameters =>
            parameters.Add(p => p.SelectedEventId, selected.EventId));

        page.WaitForAssertion(() =>
        {
            Assert.Equal(2, page.FindAll("[data-timeline-row]").Count);
            Assert.Equal(selected.DetailHref, page.Find(".operate-selected-row a").GetAttribute("href"));
            Assert.Equal(selected.Message, page.Find("#event-detail-heading").TextContent);
            Assert.Contains(selected.CorrelationId, page.Find("[aria-labelledby='event-detail-heading']").TextContent);
            Assert.Equal("38c955e23d90485d85d49063de02bd81", page.Find("#jobs table tbody td a").TextContent);
        });
        var progress = page.Find("#jobs table .operate-progress");
        Assert.Equal("progressbar", progress.GetAttribute("role"));
        Assert.Equal("50", progress.GetAttribute("aria-valuenow"));
        var headers = page.FindAll(".operate-event-table thead th").Select(header => header.TextContent).ToArray();
        Assert.Equal(v4Enabled ? ["Time", "Action", "Severity", "What", "Reference"] : ["Time", "Kind", "Severity", "Message", "Correlation"], headers);
        foreach (var row in page.FindAll("[data-timeline-row]"))
        {
            Assert.Equal(headers, row.QuerySelectorAll("td").Select(cell => cell.GetAttribute("data-label")).ToArray());
        }
        if (v4Enabled) CatalogAdminPreview.Capture("activity-selected", page.Markup);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EventFilters_SendTheSelectedTypeAndCorrelationToTheServer(bool v4Enabled)
    {
        var client = new StubOperateClient
        {
            Events = OperateSectionResult<IReadOnlyList<OperateEventRow>>.Allowed(
                [BuildEvent("evt-first", "First event", "corr-first")]),
        };
        using var context = new BunitContext();
        context.Services.AddSingleton(new ConsoleV4Options { Enabled = v4Enabled });
        context.Services.AddSingleton(ConsoleCapabilityTestManifest.All);
        context.Services.AddSingleton<IConsoleOperateObservabilityClient>(client);
        var page = context.Render<OperateObservabilityPage>();
        var filters = page.Find("form[aria-label='Operate evidence filters']");

        filters.QuerySelectorAll("label")
            .Single(label => label.QuerySelector("span")?.TextContent == "Event type")
            .QuerySelector("select")!.Change("release");
        filters.QuerySelector("input")!.Input("corr-selected");
        filters.Submit();

        page.WaitForAssertion(() =>
        {
            Assert.Equal("release", client.LastEventQuery?.EventType);
            Assert.Equal("corr-selected", client.LastEventQuery?.CorrelationId);
        });
    }

    [Theory]
    [InlineData(false, "Operate Observability")]
    [InlineData(true, "Activity")]
    public void RolloutFlag_SelectsPresentationWithoutDroppingOperationalSections(bool enabled, string heading)
    {
        using var context = new BunitContext();
        context.Services.AddSingleton(new ConsoleV4Options { Enabled = enabled });
        context.Services.AddSingleton(ConsoleCapabilityTestManifest.All);
        context.Services.AddSingleton<IConsoleOperateObservabilityClient>(new StubOperateClient());

        var page = context.Render<OperateObservabilityPage>();

        Assert.Equal(heading, page.Find("h1").TextContent);
        foreach (var id in new[] { "fleet", "events", "logs", "alerts", "rules", "jobs", "investigations" })
        {
            Assert.Single(page.FindAll($"section#{id}"));
        }

        var sections = page.FindAll("section[id]").Select(section => section.Id).ToArray();
        Assert.True(enabled
            ? Array.IndexOf(sections, "events") < Array.IndexOf(sections, "fleet")
            : Array.IndexOf(sections, "fleet") < Array.IndexOf(sections, "events"));
        Assert.Equal(enabled, page.FindAll(".activity-sync-notice").Count == 1);
        Assert.Equal(enabled, page.FindAll(".console-activity-v4").Count == 1);
        Assert.Equal(enabled, page.FindAll("section > link[rel='stylesheet'][href$='operate-activity-v4.css']").Count == 1);
        if (enabled) CatalogAdminPreview.Capture("activity-empty", page.Markup);
    }

    private static OperateEventRow BuildEvent(string id, string message, string correlation) =>
        new(id, "2026-11-09T17:30:00Z", "info", "release", "publication", message,
            "production", "server-1", correlation, "trace-1", "request-1", null, null, [], [], [], null);

    [Fact]
    public void UnadvertisedInvestigationSectionPreservesThePageHeading()
    {
        using var context = new BunitContext();
        context.Services.AddSingleton<IConsoleCapabilityManifest>(new ConsoleCapabilityManifest());
        context.Services.AddSingleton<IConsoleOperateObservabilityClient>(new StubOperateClient());

        var page = context.Render<OperateObservabilityPage>();

        Assert.Single(page.FindAll("h1"));
        Assert.Contains(page.FindAll("h2"), heading => heading.TextContent == "Investigations are not available in this release");
        Assert.Empty(page.FindAll("#investigations"));
    }

    [Fact]
    public void EventDeepLink_WhenEventPageEmpty_StillRendersMissingDetailSurface()
    {
        using var ctx = new Bunit.BunitContext();
        ctx.Services.AddSingleton(ConsoleCapabilityTestManifest.All);
        ctx.Services.AddSingleton<IConsoleOperateObservabilityClient>(new StubOperateClient());

        var page = ctx.Render<OperateObservabilityPage>(parameters =>
            parameters.Add(p => p.SelectedEventId, "evt-unknown"));

        page.WaitForAssertion(
            () =>
            {
                // The empty-list context is still shown...
                Assert.Contains("No matching events", page.Markup, StringComparison.Ordinal);
                // ...but the deep link is no longer swallowed: the missing-detail surface renders.
                Assert.Contains(
                    "Event 'evt-unknown' was not found in the loaded server event page.",
                    page.Markup,
                    StringComparison.Ordinal);
            },
            TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void AlertDeepLink_WhenAlertPageEmpty_StillRendersMissingDetailSurface()
    {
        using var ctx = new Bunit.BunitContext();
        ctx.Services.AddSingleton(ConsoleCapabilityTestManifest.All);
        ctx.Services.AddSingleton<IConsoleOperateObservabilityClient>(new StubOperateClient());

        var page = ctx.Render<OperateObservabilityPage>(parameters =>
            parameters.Add(p => p.SelectedAlertId, "alert-unknown"));

        page.WaitForAssertion(
            () =>
            {
                Assert.Contains("No active alerts", page.Markup, StringComparison.Ordinal);
                Assert.Contains(
                    "Alert 'alert-unknown' was not found in the loaded server alert page.",
                    page.Markup,
                    StringComparison.Ordinal);
            },
            TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void JobDeepLink_WhenJobListEmpty_StillRendersDetailFromIndependentRead()
    {
        // The job list is empty, but the deep-linked job resolves through its own server read.
        var stub = new StubOperateClient
        {
            JobDetail = jobRunId => OperateSectionResult<OperateJobRun>.Allowed(BuildJob(jobRunId)),
        };

        using var ctx = new Bunit.BunitContext();
        ctx.Services.AddSingleton(ConsoleCapabilityTestManifest.All);
        ctx.Services.AddSingleton<IConsoleOperateObservabilityClient>(stub);
        // The unified job-run deep link also embeds the workflow job-evidence panel, which binds
        // IStudioWorkflowPackageClient. The unsupported client returns null evidence (missing-binding).
        ctx.Services.AddSingleton<IStudioWorkflowPackageClient>(new UnsupportedStudioWorkflowPackageClient());

        var page = ctx.Render<OperateObservabilityPage>(parameters =>
            parameters.Add(p => p.SelectedJobRunId, "job-deep-001"));

        page.WaitForAssertion(
            () =>
            {
                // The empty job list is still shown as context...
                Assert.Contains("No jobs", page.Markup, StringComparison.Ordinal);
                // ...and the independently-read job detail renders despite the empty list.
                Assert.Contains("job-deep-001", page.Markup, StringComparison.Ordinal);
                Assert.Contains("Deep-linked job is running.", page.Markup, StringComparison.Ordinal);
            },
            TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void JobDeepLink_WhenJobListReadFails_StillRendersDetailFromIndependentRead()
    {
        // The job list read is forbidden, but the deep-linked job detail is a separate read
        // that the active profile is allowed to make.
        var stub = new StubOperateClient
        {
            Jobs = OperateSectionResult<IReadOnlyList<OperateJobRun>>.Denied(
                OperateSectionStatus.Forbidden,
                "Jobs list is forbidden for this profile."),
            JobDetail = jobRunId => OperateSectionResult<OperateJobRun>.Allowed(BuildJob(jobRunId)),
        };

        using var ctx = new Bunit.BunitContext();
        ctx.Services.AddSingleton(ConsoleCapabilityTestManifest.All);
        ctx.Services.AddSingleton<IConsoleOperateObservabilityClient>(stub);
        ctx.Services.AddSingleton<IStudioWorkflowPackageClient>(new UnsupportedStudioWorkflowPackageClient());

        var page = ctx.Render<OperateObservabilityPage>(parameters =>
            parameters.Add(p => p.SelectedJobRunId, "job-deep-002"));

        page.WaitForAssertion(
            () =>
            {
                // The failed list read is still surfaced as context...
                Assert.Contains("Jobs list is forbidden for this profile.", page.Markup, StringComparison.Ordinal);
                // ...and the independently-read job detail is no longer hidden by the list failure.
                Assert.Contains("job-deep-002", page.Markup, StringComparison.Ordinal);
                Assert.Contains("Deep-linked job is running.", page.Markup, StringComparison.Ordinal);
            },
            TimeSpan.FromSeconds(5));
    }

    private static OperateJobRun BuildJob(string jobRunId) => new(
        JobRunId: jobRunId,
        Source: "Publishing",
        JobType: "publish",
        Queue: "operator-publishing",
        Status: new OperateStatus("running", "Deep-linked job is running."),
        SubmittedBy: "tester@honua.example",
        SubmittedAt: "2026-05-26 10:00 HST",
        EnvironmentId: "prod",
        ServerId: "honua-prod-01",
        ProgressPercent: 50,
        FailureClassification: "none",
        ResourceRefs: [],
        Stages: [],
        Logs: [],
        Artifacts: [],
        Metrics: [],
        AllowedActions: [],
        RelatedObjects: []);

    private sealed class StubOperateClient : IConsoleOperateObservabilityClient
    {
        public OperateSectionResult<IReadOnlyList<OperateEventRow>> Events { get; init; } =
            OperateSectionResult<IReadOnlyList<OperateEventRow>>.Allowed([]);

        public OperateEventQuery? LastEventQuery { get; private set; }

        public OperateSectionResult<IReadOnlyList<OperateJobRun>> Jobs { get; init; } =
            OperateSectionResult<IReadOnlyList<OperateJobRun>>.Allowed([]);

        public Func<string, OperateSectionResult<OperateJobRun>> JobDetail { get; init; } =
            _ => OperateSectionResult<OperateJobRun>.Denied(OperateSectionStatus.Missing, "Job not found.");

        public Task<OperateSectionResult<OperateFleetOverview>> GetOverviewAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(OperateSectionResult<OperateFleetOverview>.Allowed(OperateFleetOverview.Empty));

        public Task<OperateSectionResult<IReadOnlyList<OperateEventRow>>> QueryEventsAsync(OperateEventQuery query, CancellationToken cancellationToken = default)
        {
            LastEventQuery = query;
            return Task.FromResult(Events);
        }

        public Task<OperateSectionResult<OperateLogsView>> GetLogsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(OperateSectionResult<OperateLogsView>.Allowed(OperateLogsView.Empty));

        public Task<OperateSectionResult<IReadOnlyList<OperateAlertRecord>>> GetAlertsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(OperateSectionResult<IReadOnlyList<OperateAlertRecord>>.Allowed([]));

        public Task<OperateSectionResult<OperateRulesView>> GetRulesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(OperateSectionResult<OperateRulesView>.Allowed(OperateRulesView.Empty));

        public Task<OperateSectionResult<IReadOnlyList<OperateJobRun>>> GetJobsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Jobs);

        public Task<OperateSectionResult<IReadOnlyList<OperateJobRun>>> GetJobsAsync(string? kind, CancellationToken cancellationToken = default) =>
            GetJobsAsync(cancellationToken);

        public Task<OperateSectionResult<IReadOnlyList<OperateJobRun>>> GetGeoprocessingJobsAsync(CancellationToken cancellationToken = default) =>
            GetJobsAsync(cancellationToken);

        public Task<OperateSectionResult<OperateJobRun>> GetJobDetailAsync(string jobRunId, CancellationToken cancellationToken = default) =>
            Task.FromResult(JobDetail(jobRunId));

        public Task<OperateSectionResult<OperateJobControlOutcome>> CancelJobAsync(string jobRunId, CancellationToken cancellationToken = default) =>
            Task.FromResult(OperateSectionResult<OperateJobControlOutcome>.Denied(OperateSectionStatus.Unavailable, "n/a"));

        public Task<OperateSectionResult<OperateJobControlOutcome>> RetryJobAsync(string jobRunId, CancellationToken cancellationToken = default) =>
            Task.FromResult(OperateSectionResult<OperateJobControlOutcome>.Denied(OperateSectionStatus.Unavailable, "n/a"));

        public Task<OperateSectionResult<OperateJobStepsView>> GetJobStepsAsync(string jobRunId, CancellationToken cancellationToken = default) =>
            Task.FromResult(OperateSectionResult<OperateJobStepsView>.Allowed(OperateJobStepsView.Empty));

        public Task<OperateSectionResult<IReadOnlyList<OperateInvestigation>>> GetInvestigationsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(OperateSectionResult<IReadOnlyList<OperateInvestigation>>.Allowed([]));

        public Task<OperateSectionResult<IReadOnlyList<OperateRecentError>>> GetRecentErrorsAsync(int limit = 10, CancellationToken cancellationToken = default) =>
            Task.FromResult(OperateSectionResult<IReadOnlyList<OperateRecentError>>.Allowed([]));
    }
}
