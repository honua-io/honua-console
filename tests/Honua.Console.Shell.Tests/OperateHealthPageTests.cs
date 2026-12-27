using System.Text.RegularExpressions;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Honua.Console.Shell.Tests;

public sealed class OperateHealthPageTests
{
    [Fact]
    public async Task ManagedComposeHealth_ShowsObservedServiceAndUnavailableState()
    {
        const string json = """
            {"overallStatus":"Degraded","managedTargets":[
              {"targetId":"compose-local","available":true,"status":"Unhealthy",
               "services":[{"name":"worker","status":"Unhealthy"}]},
              {"targetId":"unavailable","available":false,"status":"Unknown",
               "services":[{"name":"worker","status":"Healthy"}]}]}
            """;
        var snapshot = System.Text.Json.JsonSerializer.Deserialize<OpsHealthSnapshotResponse>(json)!;
        var view = OpsHealthDataSource.Map(snapshot);
        Assert.Equal("Unhealthy", view.ManagedTargets[0].Services[0].ObservedStatus);
        Assert.False(view.ManagedTargets[1].Available);
        var html = await RenderAsync(new StubOpsHealthDataSource { Result = OperateSectionResult<OpsHealthView>.Allowed(view) });
        Assert.Contains("data-managed-target=\"compose-local\"", html, StringComparison.Ordinal);
        Assert.Contains("data-managed-service=\"worker\"", html, StringComparison.Ordinal);
        Assert.Contains("Unhealthy", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("unavailable", html, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RendersSnapshotSectionsAndFlagsSloBreach()
    {
        var view = OpsHealthDataSource.Map(BuildSnapshot());
        var html = await RenderAsync(new StubOpsHealthDataSource
        {
            Result = OperateSectionResult<OpsHealthView>.Allowed(view)
        });

        Assert.Contains("Health", html);
        Assert.Contains("GeoServices", html);
        Assert.Contains("Latency and error rate by protocol", html);
        Assert.Contains("SLO breach", html);          // GeoServices p95 breach flagged.
        Assert.Contains("Platform release", html);
        Assert.Contains("worker-plane", html);         // mismatched component listed.
        Assert.Contains("Version mismatch", html);
        Assert.Contains("Cache hit ratio", html);
        Assert.Contains("Last 5 min", html);
        Assert.Contains("1 protocol", html);
        Assert.DoesNotContain("1 protocols", html);

        // console#292 scope item 3: every degraded/breach badge deep-links to its actionable
        // surface — no dead ends. The fixture's SLO breach and deploy-readiness "blocked" status
        // both breach, so both drilldowns must render.
        Assert.Contains("data-health-drilldown=\"serving-latency\"", html, StringComparison.Ordinal);
        Assert.Contains("data-health-drilldown=\"deploy\"", html, StringComparison.Ordinal);
        Assert.Contains("href=\"/operate/copilot\"", html, StringComparison.Ordinal);
        Assert.Contains("href=\"/operate/deploy#operations\"", html, StringComparison.Ordinal);

        // The healthy geoprocessing/alert-dispatch sections in this fixture are not breaches,
        // so they must NOT render a drilldown link (a healthy badge is not a dead end either).
        Assert.DoesNotContain("data-health-drilldown=\"geoprocessing\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("data-health-drilldown=\"alert-dispatch\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnhealthyOverallWithoutMetricBreachesDoesNotSayNothingIsBreaching()
    {
        var snapshot = new OpsHealthSnapshotResponse
        {
            GeneratedAt = DateTimeOffset.Parse("2026-06-06T10:00:00Z"),
            OverallStatus = "Unhealthy",
            Health = new OpsHealthChecksResponse
            {
                Status = "Unhealthy",
                TotalDurationMs = 10,
                Entries = [new OpsHealthCheckEntryResponse { Name = "storage", Status = "Unhealthy", DurationMs = 10 }]
            },
            ServingLatency = new OpsServingLatencyResponse { WindowSeconds = 300, Protocols = [] },
            Database = new OpsDatabaseResponse { CacheHitRatio = 0.9, CacheLookups = 500, ErrorRate = 0.0 }
        };

        var view = OpsHealthDataSource.Map(snapshot);
        var html = await RenderAsync(new StubOpsHealthDataSource
        {
            Result = OperateSectionResult<OpsHealthView>.Allowed(view)
        });

        Assert.Equal(0, view.BreachCount);
        Assert.DoesNotContain("Nothing is breaching.", html, StringComparison.Ordinal);
        Assert.DoesNotContain("All monitored signals within target.", html, StringComparison.Ordinal);
        Assert.Contains("overall health is critical.", html, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(0, 0, "A coordinated deploy is blocked.")]
    [InlineData(2, 0, "A coordinated deploy is blocked by pending migrations.")]
    [InlineData(1, 1, "A coordinated deploy is blocked by pending contract scripts.")]
    public void BlockedDeployNamesItsActualCause(int pendingMigrations, int pendingContractScripts, string expected)
    {
        var snapshot = BuildSnapshot();
        snapshot.Deploy = new OpsDeployReadinessResponse
        {
            Status = "blocked",
            ReadyForCoordinatedDeploy = false,
            PendingMigrationsCount = pendingMigrations,
            PendingContractScriptsCount = pendingContractScripts,
        };

        var view = OpsHealthDataSource.Map(snapshot);

        Assert.Equal(expected, view.Deploy.Status.Description);
    }

    [Theory]
    [InlineData(ConsolePresentationMode.Legacy)]
    [InlineData(ConsolePresentationMode.V4)]
    public async Task EmptyGeoprocessingQueueStatesItOnce(ConsolePresentationMode presentation)
    {
        var snapshot = BuildSnapshot();
        snapshot.Geoprocessing = new OpsGpQueueResponse { TotalActive = 0, Available = true, Buckets = [] };
        var html = await RenderAsync(new StubOpsHealthDataSource
        {
            Result = OperateSectionResult<OpsHealthView>.Allowed(OpsHealthDataSource.Map(snapshot))
        }, presentation);

        Assert.Single(Regex.Matches(html, "No active geoprocessing jobs"));
        Assert.DoesNotContain("Geoprocessing queues", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RendersTrendChartsWithBreachChipWhenHistoryIsAllowed()
    {
        var view = OpsHealthDataSource.Map(BuildSnapshot());
        var trend = OpsHealthTrendMapper.Map(BuildHistory(), OpsHealthTrendRangeSelection.LastHour.Label);
        var html = await RenderAsync(new StubOpsHealthDataSource
        {
            Result = OperateSectionResult<OpsHealthView>.Allowed(view),
            TrendResult = OperateSectionResult<OpsHealthTrendView>.Allowed(trend)
        });

        Assert.Contains("Trends · Last hour", html);
        Assert.Contains("data-trend-grid", html, StringComparison.Ordinal);
        Assert.Contains("GeoServices latency", html);
        Assert.Contains("data-trend-breach-chip", html, StringComparison.Ordinal); // p95 1500ms breaches.
        Assert.Contains("Geoprocessing queue", html);
        Assert.Contains("Alert-dispatch backlog", html);
    }

    [Fact]
    public async Task RendersFirstRunSkeletonWhenHistoryIsEmpty()
    {
        var view = OpsHealthDataSource.Map(BuildSnapshot());
        var emptyHistory = new OpsHealthHistoryResponse
        {
            GeneratedAt = DateTimeOffset.Parse("2026-06-06T10:00:00Z"),
            Resolution = "1m",
            WindowSeconds = 3600,
            From = DateTimeOffset.Parse("2026-06-06T09:00:00Z"),
            To = DateTimeOffset.Parse("2026-06-06T10:00:00Z"),
            PerReplica = false,
            Latency = [],
            Vitals = []
        };
        var trend = OpsHealthTrendMapper.Map(emptyHistory, OpsHealthTrendRangeSelection.LastHour.Label);
        var html = await RenderAsync(new StubOpsHealthDataSource
        {
            Result = OperateSectionResult<OpsHealthView>.Allowed(view),
            TrendResult = OperateSectionResult<OpsHealthTrendView>.Allowed(trend)
        });

        Assert.Contains("Collecting baseline", html);
        Assert.Contains("first chart points appear in about 1 minute", html);
    }

    [Fact]
    public async Task RendersUnsupportedTrendMessageAgainstAnOlderServer()
    {
        var view = OpsHealthDataSource.Map(BuildSnapshot());
        var html = await RenderAsync(new StubOpsHealthDataSource
        {
            Result = OperateSectionResult<OpsHealthView>.Allowed(view),
            TrendResult = OperateSectionResult<OpsHealthTrendView>.Denied(OperateSectionStatus.Unsupported, "n/a")
        });

        // Human-first line up front; the route/PR diagnostics live in the disclosure (#311).
        Assert.Contains("Trend charts aren&#x27;t available on this server version yet", html);
        Assert.Contains("ops-health/history", html);
    }

    [Fact]
    public async Task RendersMissingBindingWhenUnbound()
    {
        var html = await RenderAsync(new StubOpsHealthDataSource
        {
            Result = OperateSectionResult<OpsHealthView>.Denied(
                OperateSectionStatus.Unavailable,
                "No active environment profile is selected. Connect an environment to load the ops-health snapshot.")
        });

        Assert.Contains("Temporarily unavailable", html);
        Assert.Contains("Connect an environment", html);
    }

    [Fact]
    public async Task RendersForbiddenState()
    {
        var html = await RenderAsync(new StubOpsHealthDataSource
        {
            Result = OperateSectionResult<OpsHealthView>.Denied(
                OperateSectionStatus.Forbidden,
                "The active environment profile is not permitted to read this surface.")
        });

        Assert.Contains("Permission required", html);
        Assert.Contains("not permitted", html);
    }

    private static readonly (string Id, string V4, string Legacy)[] SectionHeadings =
    [
        ("serving-latency-heading", "Latency and error rate by protocol · Last 5 min", "Per-Protocol Latency And Error Rate"),
        ("queues-heading", "Jobs & alert dispatch", "Jobs & alert dispatch"),
        ("geoprocessing-heading", "Geoprocessing queue", "Geoprocessing queue"),
        ("alert-dispatch-heading", "Alert dispatch", "Alert dispatch"),
        ("deploy-heading", "Deploy readiness and platform release", "Deploy Readiness And Platform Release"),
        ("database-heading", "Database vitals", "Database vitals"),
        ("health-checks-heading", "Health checks", "Health checks"),
        ("trends-heading", "Trends · Last hour", "Trends · Last hour"),
    ];

    [Fact]
    public async Task PresentationKeepsSectionsDrilldownsAndRefresh()
    {
        var view = OpsHealthDataSource.Map(BuildSnapshot());
        var html = await RenderAsync(new StubOpsHealthDataSource
        {
            Result = OperateSectionResult<OpsHealthView>.Allowed(view)
        }, ConsolePresentationMode.V4);
        var document = new AngleSharp.Html.Parser.HtmlParser().ParseDocument(html);

        Assert.Equal("Health", Assert.Single(document.QuerySelectorAll("h1")).TextContent);
        Assert.NotNull(document.QuerySelector(".console-page-heading-v4"));
        Assert.NotNull(document.QuerySelector(".console-monitoring-v4.console-health-v4"));
        Assert.Contains("operate-monitoring-v4.css", html, StringComparison.Ordinal);
        foreach (var (id, v4Text, _) in SectionHeadings)
        {
            Assert.Equal(v4Text, document.QuerySelector($"#{id}")!.TextContent);
        }
        Assert.Equal(6, document.QuerySelectorAll(".operate-section-nav a").Length);
        Assert.Null(document.QuerySelector("[data-monitoring-tabs]"));
        Assert.NotNull(document.QuerySelector("[data-refresh-health]"));
        Assert.NotNull(document.QuerySelector("[data-health-drilldown='serving-latency']"));
        Assert.NotNull(document.QuerySelector("[data-health-drilldown='deploy']"));
        V4PagePreview.Capture("health-snapshot", html);
    }

    [Fact]
    public async Task FailingHealthChecksSurfaceAboveFoldAndNeverClaimAllClear()
    {
        var snapshot = BuildFailingHealthSnapshot();

        var html = await RenderAsync(new StubOpsHealthDataSource
        {
            Result = OperateSectionResult<OpsHealthView>.Allowed(OpsHealthDataSource.Map(snapshot))
        }, ConsolePresentationMode.V4);
        var document = new AngleSharp.Html.Parser.HtmlParser().ParseDocument(html);

        var breachBanner = document.QuerySelector("[data-health-breaches]")!.TextContent;
        Assert.Contains("2 of 3 health checks are failing", breachBanner, StringComparison.Ordinal);
        Assert.DoesNotContain("Nothing is breaching.", breachBanner, StringComparison.Ordinal);

        // Progress bar on KPI 1 matches danger status instead of hardcoded teal.
        var overallBar = document.QuerySelectorAll("[data-kpi='overall-health'] svg rect")[1];
        Assert.Equal("var(--c-danger, #b3261e)", overallBar.GetAttribute("fill"));

        // Cache & alert badges stay honest and never glue words together.
        Assert.DoesNotContain("Not enough traffic yet cache", html, StringComparison.Ordinal);
        Assert.Contains("Cache —", document.QuerySelector("[data-kpi='database-vitals']")!.TextContent, StringComparison.Ordinal);
        Assert.Contains("Alerts: —", document.QuerySelector("[data-kpi='queues']")!.TextContent, StringComparison.Ordinal);

        // Failing checks surface in #failing-checks and sort first in #health-checks.
        var failingRows = document.QuerySelectorAll("[data-failing-checks] tbody tr");
        Assert.Equal(2, failingRows.Length);
        var allCheckNames = document.QuerySelectorAll("#health-checks tbody tr td:first-child")
            .Select(cell => cell.TextContent.Trim()).ToArray();
        Assert.Equal(["broken-worker", "slow-cache", "healthy-db"], allCheckNames);

        // Healthy/empty deploy & managed services stay collapsed when nothing is breaching.
        Assert.False(document.QuerySelector("#more")!.HasAttribute("open"));
    }

    private static OpsHealthSnapshotResponse BuildFailingHealthSnapshot()
    {
        var snapshot = BuildSnapshot();
        snapshot.OverallStatus = "Critical";
        snapshot.ServingLatency = new OpsServingLatencyResponse { WindowSeconds = 300, Protocols = [] };
        snapshot.Deploy = new OpsDeployReadinessResponse { ReadyForCoordinatedDeploy = true };
        snapshot.AlertDispatch = null;
        snapshot.Database = new OpsDatabaseResponse
        {
            CacheHitRatio = 0,
            CacheLookups = 50,
            HasConnectionPoolData = false,
            ErrorRate = 0,
        };
        snapshot.Health = new OpsHealthChecksResponse
        {
            Status = "Unhealthy",
            TotalDurationMs = 90,
            Entries =
            [
                new OpsHealthCheckEntryResponse { Name = "healthy-db", Status = "Healthy", DurationMs = 10 },
                new OpsHealthCheckEntryResponse { Name = "broken-worker", Status = "Unhealthy", DurationMs = 40, Description = "unreachable" },
                new OpsHealthCheckEntryResponse { Name = "slow-cache", Status = "Degraded", DurationMs = 40, Description = "timeout" },
            ]
        };
        return snapshot;
    }

    private static async Task<string> RenderAsync(IOpsHealthDataSource dataSource, ConsolePresentationMode presentation = ConsolePresentationMode.Legacy)
    {
        var services = new ServiceCollection();
        services.AddSingleton(new ConsoleV4Options { Enabled = presentation == ConsolePresentationMode.V4 });
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        services.AddSingleton(dataSource);
        // The Trends section renders ChartPreview, which [Inject]s IJSRuntime. Static HtmlRenderer
        // never runs OnAfterRender, so JS is never actually invoked during these render tests —
        // this no-op only satisfies DI (mirrors OperateTransitionDataSourceTests' NoOpJsRuntime for
        // MapPreview).
        services.AddSingleton<Microsoft.JSInterop.IJSRuntime>(new NoOpJsRuntime());
        services.AddSingleton<Microsoft.AspNetCore.Components.NavigationManager, StaticRenderNavigationManager>();
        var provider = services.BuildServiceProvider();

        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        return await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var output = await renderer.RenderComponentAsync<OperateHealthPage>(ParameterView.Empty);
            return output.ToHtmlString();
        });
    }

    private sealed class NoOpJsRuntime : Microsoft.JSInterop.IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => default;

        public ValueTask<TValue> InvokeAsync<TValue>(
            string identifier,
            CancellationToken cancellationToken,
            object?[]? args) => default;
    }

    private static OpsHealthSnapshotResponse BuildSnapshot() => new()
    {
        GeneratedAt = DateTimeOffset.Parse("2026-06-06T10:00:00Z"),
        OverallStatus = "Degraded",
        Health = new OpsHealthChecksResponse
        {
            Status = "Degraded",
            TotalDurationMs = 142,
            Entries = [new OpsHealthCheckEntryResponse { Name = "database", Status = "Healthy", DurationMs = 40 }]
        },
        ServingLatency = new OpsServingLatencyResponse
        {
            WindowSeconds = 300,
            Protocols =
            [
                new OpsServingLatencyProtocolResponse
                {
                    Protocol = "GeoServices",
                    RequestCount = 1200,
                    ErrorCount = 2,
                    ErrorRate = 0.002,
                    P50Ms = 40,
                    P95Ms = 1500,
                    P99Ms = 2100,
                    MaxMs = 3000
                }
            ]
        },
        Geoprocessing = new OpsGpQueueResponse
        {
            TotalActive = 1,
            Available = true,
            Buckets = [new OpsGpQueueBucketResponse { Status = "Running", Backend = "local", Count = 1 }]
        },
        AlertDispatch = new OpsAlertDispatchResponse
        {
            DispatcherRunning = true,
            DispatcherEnabled = true,
            StoragePollFailing = false,
            PendingCount = 0,
            DeadLetteredCount = 0
        },
        Deploy = new OpsDeployReadinessResponse
        {
            Status = "blocked",
            ReadyForCoordinatedDeploy = false,
            PendingMigrationsCount = 1,
            PendingContractScriptsCount = 1,
            PlatformRelease = new OpsPlatformReleaseResponse
            {
                ReleaseVersion = "2026.06.1",
                ReleaseDeclared = true,
                IsCoVersioned = false,
                SkewedIds = ["worker-plane"]
            }
        },
        Database = new OpsDatabaseResponse
        {
            ConnectionPoolUtilization = 0.42,
            HasConnectionPoolData = true,
            ActiveConnections = 5,
            CacheHitRatio = 0.91,
            ErrorRate = 0.004
        }
    };

    private static OpsHealthHistoryResponse BuildHistory() => new()
    {
        GeneratedAt = DateTimeOffset.Parse("2026-06-06T10:00:00Z"),
        Resolution = "1m",
        WindowSeconds = 3600,
        From = DateTimeOffset.Parse("2026-06-06T09:00:00Z"),
        To = DateTimeOffset.Parse("2026-06-06T10:00:00Z"),
        PerReplica = false,
        Latency =
        [
            new OpsHealthHistoryLatencySeriesResponse
            {
                Protocol = "GeoServices",
                Points =
                [
                    new OpsHealthHistoryLatencyPointResponse
                    {
                        BucketStart = DateTimeOffset.Parse("2026-06-06T09:55:00Z"),
                        RequestCount = 100,
                        ErrorCount = 2,
                        ErrorRate = 0.002,
                        P50Ms = 40,
                        P95Ms = 1500, // breaches the shared p95 SLO heuristic.
                        P99Ms = 2100,
                        MaxMs = 3000
                    }
                ]
            }
        ],
        Vitals =
        [
            new OpsHealthHistoryVitalsPointResponse
            {
                BucketStart = DateTimeOffset.Parse("2026-06-06T09:55:00Z"),
                OverallStatus = "Degraded",
                GpQueueTotal = 1,
                GpQueueBreakdown = new Dictionary<string, int> { ["Running|local"] = 1 },
                AlertPending = 4,
                AlertDeadLettered = 1,
                DbActiveConnections = 5,
                CacheHitRatio = 0.91,
                ErrorRate = 0.004
            }
        ]
    };

    private sealed class StubOpsHealthDataSource : IOpsHealthDataSource
    {
        public OperateSectionResult<OpsHealthView> Result { get; init; } =
            OperateSectionResult<OpsHealthView>.Denied(OperateSectionStatus.Unavailable, "n/a");

        public OperateSectionResult<OpsHealthTrendView> TrendResult { get; init; } =
            OperateSectionResult<OpsHealthTrendView>.Denied(OperateSectionStatus.Unsupported, "n/a");

        public Task<OperateSectionResult<OpsHealthView>> GetSnapshotAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Result);

        public Task<OperateSectionResult<OpsHealthTrendView>> GetHistoryAsync(
            OpsHealthTrendRangeSelection selection, CancellationToken cancellationToken = default) =>
            Task.FromResult(TrendResult);
    }
}
