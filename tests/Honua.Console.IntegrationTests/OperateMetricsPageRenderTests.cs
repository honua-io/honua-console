using Bunit;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed class OperateMetricsPageRenderTests
{
    [Fact]
    public void Metrics_WithLiveData_RendersBarsRecommendationsAlertsAndHealthEntries()
    {
        var stub = new StubMetricsDataSource { Snapshot = BuildLiveSnapshot() };

        using var ctx = new Bunit.BunitContext();
        ctx.Services.AddSingleton<IOperateMetricsDataSource>(stub);

        var page = ctx.Render<OperateMetricsPage>();

        page.WaitForAssertion(
            () =>
            {
                // Connection-pool utilization bar + query admission.
                Assert.NotNull(page.Find("#connection-pool .operate-metric-bar"));
                Assert.Contains("42.00%", page.Markup, StringComparison.Ordinal);
                Assert.Contains("Query admission", page.Markup, StringComparison.Ordinal);
                Assert.Contains("adaptive", page.Markup, StringComparison.Ordinal);

                // Cache hit-ratio bar + server recommendations are surfaced.
                Assert.NotNull(page.Find("#cache .operate-metric-bar"));
                Assert.Contains("Tuning recommendations", page.Markup, StringComparison.Ordinal);
                Assert.Contains("tune the cache TTL", page.Markup, StringComparison.Ordinal);

                // Memory / GC (server reports Environment.WorkingSet on trunk; counts tucked in Runtime diagnostics).
                Assert.Contains("Memory working set", page.Markup, StringComparison.Ordinal);
                Assert.Contains("512 MB", page.Markup, StringComparison.Ordinal);
                var gcDetails = page.Find("[data-gc-diagnostics]");
                Assert.Equal("DETAILS", gcDetails.TagName);
                Assert.False(gcDetails.HasAttribute("open"));
                Assert.Contains("gen0 12", gcDetails.TextContent, StringComparison.Ordinal);

                // Query admission tuning details tucked inside collapsed disclosure.
                var tuningDetails = page.Find("[data-admission-tuning]");
                Assert.Equal("DETAILS", tuningDetails.TagName);
                Assert.False(tuningDetails.HasAttribute("open"));
                Assert.Contains("Lease duration EWMA", tuningDetails.TextContent, StringComparison.Ordinal);

                // Upload-queue depth bar.
                Assert.NotNull(page.Find("#upload-queue .operate-metric-bar"));

                // HTTP 5xx error-rate + server alerts are surfaced.
                Assert.NotNull(page.Find("#database-resilience .operate-metric-bar"));
                Assert.Contains("HTTP 5xx error rate", page.Markup, StringComparison.Ordinal);
                Assert.DoesNotContain("Query error rate", page.Markup, StringComparison.Ordinal);
                Assert.Contains("Database alerts", page.Markup, StringComparison.Ordinal);
                Assert.Contains("error rate is very high", page.Markup, StringComparison.Ordinal);

                // Comprehensive health links cleanly to /operate/health instead of duplicating the table.
                Assert.Empty(page.FindAll("#health table.operate-table"));
                Assert.Contains("1 of 2 checks passing", page.Find("[data-metrics-health-link]").TextContent, StringComparison.Ordinal);
                Assert.Equal("/operate/health#health-checks", page.Find("[data-metrics-health-link] a").GetAttribute("href"));

                // Color-coded for fast triage.
                Assert.Contains("console-state-success", page.Markup, StringComparison.Ordinal);
                Assert.Contains("console-state-danger", page.Markup, StringComparison.Ordinal);
            },
            TimeSpan.FromSeconds(5));
    }

    private static readonly (string Id, string V4, string Legacy)[] SectionHeadings =
    [
        ("connection-pool-heading", "Connection pool and query admission", "Connection Pool And Query Admission"),
        ("cache-heading", "Cache hit ratio", "Cache Hit Ratio"),
        ("resources-heading", "Memory", "Memory"),
        ("upload-queue-heading", "Upload queue", "Upload Queue"),
        ("database-resilience-heading", "Database resilience", "Database Resilience"),
        ("health-heading", "Dependency health checks", "Dependency Health Checks"),
    ];

    [Fact]
    public void Metrics_PresentationKeepsEverySectionAndBar()
    {
        using var ctx = new Bunit.BunitContext();
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        ctx.Services.AddSingleton<IOperateMetricsDataSource>(new StubMetricsDataSource { Snapshot = BuildLiveSnapshot() });

        var page = ctx.Render<OperateMetricsPage>();

        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-metrics-health-link]")), TimeSpan.FromSeconds(5));
        Assert.Equal("Metrics", Assert.Single(page.FindAll("h1")).TextContent);
        Assert.Single(page.FindAll(".console-page-heading-v4"));
        Assert.Single(page.FindAll(".console-monitoring-v4.console-metrics-v4"));
        Assert.Contains("operate-monitoring-v4.css", page.Markup, StringComparison.Ordinal);
        foreach (var (id, v4Text, _) in SectionHeadings)
        {
            Assert.Equal(v4Text, page.Find($"#{id}").TextContent);
        }
        Assert.Equal(5, page.FindAll(".operate-section-nav a").Count);
        Assert.Empty(page.FindAll("[data-monitoring-tabs]"));
        foreach (var section in new[] { "#connection-pool", "#cache", "#upload-queue", "#database-resilience" })
        {
            Assert.NotEmpty(page.FindAll($"{section} .operate-metric-bar"));
        }

        CatalogAdminPreview.CaptureV4("metrics-live", page.Markup);
    }

    [Fact]
    public void Metrics_WhenNoEnvironmentBound_RendersMissingBindingState()
    {
        var unavailable = OperateMetricsAllUnavailable(
            "No active environment profile is selected. Connect an environment to load server metrics.");
        var stub = new StubMetricsDataSource { Snapshot = unavailable };

        using var ctx = new Bunit.BunitContext();
        ctx.Services.AddSingleton<IOperateMetricsDataSource>(stub);

        var page = ctx.Render<OperateMetricsPage>();

        page.WaitForAssertion(
            () =>
            {
                Assert.Contains("Temporarily unavailable", page.Markup, StringComparison.Ordinal);
                Assert.Contains("Connect an environment to load server metrics", page.Markup, StringComparison.Ordinal);
                // No fabricated metric bars are rendered.
                Assert.Empty(page.FindAll(".operate-metric-bar span"));
            },
            TimeSpan.FromSeconds(5));
    }

    private static OperateMetricsSnapshot OperateMetricsAllUnavailable(string message) => new(
        OperateMetricSection<OperateConnectionPoolMetric>.Denied(OperateSectionStatus.Unavailable, message),
        OperateMetricSection<OperateCacheMetric>.Denied(OperateSectionStatus.Unavailable, message),
        OperateMetricSection<OperateResourceMetric>.Denied(OperateSectionStatus.Unavailable, message),
        OperateMetricSection<OperateUploadQueueMetric>.Denied(OperateSectionStatus.Unavailable, message),
        OperateMetricSection<OperateDatabaseResilienceMetric>.Denied(OperateSectionStatus.Unavailable, message),
        OperateMetricSection<OperateComprehensiveHealthMetric>.Denied(OperateSectionStatus.Unavailable, message));

    private static OperateMetricsSnapshot BuildLiveSnapshot()
    {
        var success = new OperateStatus("healthy", "ok");
        var danger = new OperateStatus("critical", "bad");

        var pool = new OperateConnectionPoolMetric(
            new OperateMetricBar(42, "42.00%", success, HasData: true),
            success,
            "Healthy",
            TotalFailures: 3,
            TotalTimeouts: 1,
            new OperateQueryAdmissionMetric(
                AdaptiveEnabled: true,
                CurrentLimit: 8,
                MinLimit: 2,
                MaxLimit: 16,
                InFlight: 5,
                AvailableSlots: 3,
                QueuedWaiters: 0,
                TargetDurationMs: 50,
                DurationEwmaMs: 47.5,
                QueueWaitEwmaMs: 1.2,
                AdjustmentCount: 4,
                LastAdjustmentDirection: "up",
                new OperateMetricBar(62.5, "5 / 8", success, HasData: true)),
            "2026-06-06 10:00:00 UTC");

        var cache = new OperateCacheMetric(
            new OperateMetricBar(62, "62.00%", new OperateStatus("warning", "low"), HasData: true),
            new OperateStatus("warning", "low"),
            ["Consider tune the cache TTL values or cache size limits."],
            "2026-06-06 10:00:00 UTC");

        var resources = new OperateResourceMetric(
            MemoryUsageMB: 512,
            MemoryUsageBytes: 512L * 1024 * 1024,
            MemoryPressureLevel: "low",
            PressureStatus: success,
            Health: success,
            Gen0Collections: 12,
            Gen1Collections: 4,
            Gen2Collections: 1,
            GcTotalMemoryBytes: 256L * 1024 * 1024,
            "2026-06-06 10:00:00 UTC");

        var queue = new OperateUploadQueueMetric(
            new OperateMetricBar(20, "2 / 10", success, HasData: true),
            QueueDepthValue: 2,
            MaxQueueDepth: 10,
            ActiveUploads: 1,
            MaxConcurrentUploads: 4,
            success,
            "2026-06-06 10:00:00 UTC");

        var db = new OperateDatabaseResilienceMetric(
            new OperateMetricBar(12, "12.00%", danger, HasData: true),
            CircuitBreakerEnabled: true,
            ConnectionFailures: 2,
            QueryFailures: 7,
            new OperateMetricBar(91, "91.00%", danger, HasData: true),
            danger,
            "Degraded",
            ["Critical: Database query error rate is very high (12.00%)"],
            "2026-06-06 10:00:00 UTC");

        var health = new OperateComprehensiveHealthMetric(
            new OperateStatus("degraded", "degraded"),
            "Degraded",
            "142.0 ms",
            [
                new OperateHealthCheckEntry("database", success, "Healthy", "40.0 ms", "OK"),
                new OperateHealthCheckEntry("cache", new OperateStatus("warning", "slow"), "Degraded", "102.0 ms", "Slow"),
            ],
            "2026-06-06 10:00:00 UTC");

        return new OperateMetricsSnapshot(
            OperateMetricSection<OperateConnectionPoolMetric>.Allowed(pool),
            OperateMetricSection<OperateCacheMetric>.Allowed(cache),
            OperateMetricSection<OperateResourceMetric>.Allowed(resources),
            OperateMetricSection<OperateUploadQueueMetric>.Allowed(queue),
            OperateMetricSection<OperateDatabaseResilienceMetric>.Allowed(db),
            OperateMetricSection<OperateComprehensiveHealthMetric>.Allowed(health));
    }

    private sealed class StubMetricsDataSource : IOperateMetricsDataSource
    {
        public required OperateMetricsSnapshot Snapshot { get; init; }

        public Task<OperateMetricsSnapshot> GetSnapshotAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Snapshot);
    }
}
