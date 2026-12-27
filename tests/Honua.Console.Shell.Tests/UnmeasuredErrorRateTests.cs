using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Honua.Console.Shell.Tests;

public sealed class UnmeasuredErrorRateTests
{
    [Theory]
    [InlineData(ErrorRateAnswers.Null, null)]
    [InlineData(ErrorRateAnswers.Missing, null)]
    [InlineData(ErrorRateAnswers.Zero, 0d)]
    public async Task TheHealthAnswerIsRead(string answer, double? expected)
    {
        var result = await new ErrorRateAnswers(answer).HealthClient().GetSnapshotAsync();

        Assert.Equal(OperateSectionStatus.Allowed, result.Status);
        Assert.Equal<double?>(expected, result.Value!.Database!.ErrorRate);
        Assert.Equal<double?>(expected, Assert.Single(result.Value.ServingLatency!.Protocols!).ErrorRate);
        Assert.Equal(5, result.Value.Database.ActiveConnections);
    }

    [Theory]
    [InlineData(ErrorRateAnswers.Null, null)]
    [InlineData(ErrorRateAnswers.Missing, null)]
    [InlineData(ErrorRateAnswers.Zero, 0d)]
    public async Task TheHistoryIsRead(string answer, double? expected)
    {
        var result = await new ErrorRateAnswers(answer).HealthClient().GetHistoryAsync(ConsoleOpsHealthHistoryQuery.Default);

        Assert.Equal(OperateSectionStatus.Allowed, result.Status);
        Assert.Equal<double?>([0.002, expected, 0.004], result.Value!.Latency![0].Points!.Select(point => (double?)point.ErrorRate));
        Assert.Equal<double?>(expected, Assert.Single(result.Value.Vitals!).ErrorRate);
    }

    [Theory]
    [InlineData(ErrorRateAnswers.Null, null)]
    [InlineData(ErrorRateAnswers.Missing, null)]
    [InlineData(ErrorRateAnswers.Zero, 0d)]
    public async Task TheResilienceMetricsAreRead(string answer, double? expected)
    {
        var result = await new ErrorRateAnswers(answer).MetricsClient().GetDatabaseResilienceMetricsAsync();

        Assert.Equal(OperateSectionStatus.Allowed, result.Status);
        Assert.Equal<double?>(expected, result.Value!.Resilience!.ErrorRate);
        Assert.Equal(7, result.Value.Resilience.QueryFailures);
    }

    [Fact]
    public async Task LiveUpdatesGoOnAfterOneWithoutARate()
    {
        var updates = Update(1, new ErrorRateAnswers(ErrorRateAnswers.Null)) + Update(2, new ErrorRateAnswers(ErrorRateAnswers.Zero));
        var http = new HttpClient(new DelegateHttpHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("id: admin:0\nevent: status\ndata: {}\n\n" + updates, Encoding.UTF8, "text/event-stream"),
        })));
        await using var client = new SseConsoleOpsHealthRealtimeClient(
            http, ErrorRateAnswers.Profiles(), new CurrentAuthority(), NullLogger<SseConsoleOpsHealthRealtimeClient>.Instance);
        var rates = new List<double?>();
        var second = new TaskCompletionSource();
        client.SnapshotReceived += snapshot =>
        {
            rates.Add(snapshot.Database!.ErrorRate);
            if (rates.Count == 2) second.TrySetResult();
        };

        await client.StartAsync();
        await second.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal<double?>([null, 0], rates);
    }

    [Theory]
    [InlineData(ErrorRateAnswers.Null)]
    [InlineData(ErrorRateAnswers.Missing)]
    public void TheHealthPageShowsThatTheRateIsUnknown(string answer)
    {
        using var context = new BunitContext();
        var page = RenderHealth(context, answer);

        var bar = page.Find("[aria-label='Server error rate: Not enough data']");
        Assert.Contains("console-state-neutral", bar.ClassList);
        Assert.Empty(bar.Children);
        Assert.Contains("5 active connections · Error rate: Not enough data", page.Markup, StringComparison.Ordinal);
        Assert.Contains(page.FindAll("[data-kpi='overall-health'] p"), text => text.TextContent == "Not every error rate was measured.");
        Assert.Equal("No known breach. Not every error rate was measured.", page.Find("[data-health-breaches]").TextContent.Trim());
        Assert.DoesNotContain("Nothing is breaching.", page.Markup, StringComparison.Ordinal);
        Assert.Equal("Not enough data", page.FindAll("#serving-latency tbody td")[3].TextContent);
        Assert.Equal("Not enough data", Assert.Single(page.FindAll("[data-trend-error-rate-unknown]")).TextContent);
        Assert.DoesNotContain("0.0%", page.Markup, StringComparison.Ordinal);
        Assert.Empty(page.FindAll("[data-trend-breach-chip]"));
    }

    [Fact]
    public void TheHealthPageShowsARateOfZero()
    {
        using var context = new BunitContext();
        var page = RenderHealth(context, ErrorRateAnswers.Zero);

        Assert.Contains("console-state-success", page.Find("[aria-label='Server error rate: 0.0%']").ClassList);
        Assert.Contains("0.0% errors", page.Markup, StringComparison.Ordinal);
        Assert.Contains("All monitored signals within target.", page.Markup, StringComparison.Ordinal);
        Assert.Equal("All checks passing and no SLO breaches.", page.Find("[data-health-breaches]").TextContent.Trim());
        Assert.DoesNotContain("Not enough data", page.Markup, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(ErrorRateAnswers.Null)]
    [InlineData(ErrorRateAnswers.Missing)]
    public void TheMetricsPageShowsThatTheRateIsUnknown(string answer)
    {
        using var context = new BunitContext();
        var page = RenderMetrics(context, answer);

        var card = page.Find("[data-kpi='metrics-resilience']");
        Assert.Equal("Not enough data", card.QuerySelector("h2")!.TextContent);
        Assert.Contains("console-state-neutral", card.QuerySelector(".console-status")!.ClassList);
        Assert.Null(card.QuerySelector("svg"));
        Assert.Empty(page.Find("[aria-label='Error rate: Not enough data']").Children);
        Assert.DoesNotContain("0.0%", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void TheMetricsPageShowsARateOfZero()
    {
        using var context = new BunitContext();
        var page = RenderMetrics(context, ErrorRateAnswers.Zero);

        var card = page.Find("[data-kpi='metrics-resilience']");
        Assert.Equal("0.0%", card.QuerySelector("h2")!.TextContent);
        Assert.Contains("console-state-success", card.QuerySelector(".console-status")!.ClassList);
        Assert.NotNull(card.QuerySelector("svg"));
    }

    [Fact]
    public async Task TheChartHasAGapWhereTheRateIsMissing()
    {
        var history = await new ErrorRateAnswers(ErrorRateAnswers.Null).HealthClient().GetHistoryAsync(ConsoleOpsHealthHistoryQuery.Default);
        var series = OpsHealthTrendMapper.Map(history.Value!, "Last hour").LatencySeries[0];

        var spec = JsonNode.Parse(OpsHealthTrendCharts.BuildErrorRateSpec(series, seamAt: null)!)!;

        Assert.Equal<double?>([0.2, null, 0.4], spec["data"]!["values"]!.AsArray().Select(row => (double?)row!["value"]));
        Assert.False(series.HasBreach);
    }

    [Theory]
    [InlineData(120, "healthy")]
    [InlineData(1500, "warning")]
    public async Task AProtocolWithoutARateIsJudgedByItsLatency(double p95Ms, string state)
    {
        var view = await ReadViewAsync(new ErrorRateAnswers(ErrorRateAnswers.Null) { P95Ms = p95Ms, Requests = 40 });

        var row = Assert.Single(view.ServingLatency.Rows);
        Assert.Equal(state, row.Status.NormalizedState);
        Assert.Contains("The error rate was not measured.", row.Status.Description, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1500, "\"errorRate\": 0.5,")]
    [InlineData(1500, ErrorRateAnswers.Null)]
    public async Task AQuietProtocolIsNotFlaggedAsAnSloBreach(double p95Ms, string errorRate)
    {
        var view = await ReadViewAsync(new ErrorRateAnswers(errorRate) { P95Ms = p95Ms, Requests = 1, Errors = 1 });

        var row = Assert.Single(view.ServingLatency.Rows);
        Assert.Equal("unknown", row.Status.NormalizedState);
        Assert.Contains("Not enough requests yet", row.Status.Description, StringComparison.Ordinal);
        Assert.False(view.ServingLatency.HasBreach);
    }

    [Fact]
    public void IdleCacheOnServerMetricsSaysNotEnoughTrafficYet()
    {
        var section = OperateMetricsMapper.MapCache(OperateSectionResult<CacheMetricsResponse>.Allowed(
            new CacheMetricsResponse
            {
                HitRatio = 0.0,
                HitRatioPercentage = "0.00%",
                Lookups = 5,
                IsHealthy = true,
            }));

        Assert.Equal("Not enough traffic yet", section.Value!.HitRatio.DisplayValue);
        Assert.Equal("unknown", section.Value.Health.NormalizedState);
        Assert.False(section.Value.HitRatio.HasData);
    }

    [Theory]
    [InlineData(NotMeasured, NoErrors)]
    [InlineData(NoErrors, NotMeasured)]
    [InlineData(HalfFailed, NotMeasured)]
    [InlineData(NotMeasured, NotMeasured)]
    [InlineData(NotReported, NotReported)]
    public async Task TheUpgradeCheckDoesNotJudgeAnUnknownRate(string before, string after) =>
        Assert.Equal(["unknown", "unknown"], await VerdictsAsync(before, after));

    [Fact]
    public async Task TheUpgradeCheckReportsAHighRateWhenTheEarlierOneIsUnknown() =>
        Assert.Equal(["critical", "warning"], await VerdictsAsync(NotMeasured, HalfFailed));

    [Fact]
    public async Task TheUpgradeCheckReportsAHighRateAfterOneWithoutErrors() =>
        Assert.Equal(["critical", "warning"], await VerdictsAsync(NoErrors, HalfFailed));

    private const string NotMeasured = "3 requests, no rate";
    private const string NotReported = "3 requests, rate missing";
    private const string NoErrors = "40 requests, no errors";
    private const string HalfFailed = "40 requests, 20 errors";

    private static ErrorRateAnswers Counted(string traffic) => traffic switch
    {
        NoErrors => new(ErrorRateAnswers.Zero) { Requests = 40 },
        HalfFailed => new("\"errorRate\": 0.5,") { Requests = 40, Errors = 20 },
        NotReported => new(ErrorRateAnswers.Missing),
        _ => new(ErrorRateAnswers.Null),
    };

    private static async Task<IEnumerable<string>> VerdictsAsync(string before, string after) =>
        OperateUpgradeVerifySummaryData.Build(
                OperateSectionResult<OpsHealthView>.Allowed(await ReadViewAsync(Counted(before))),
                OperateSectionResult<OpsHealthView>.Allowed(await ReadViewAsync(Counted(after))))
            .Rows.Where(row => row.Label is "Server error rate" or "SLO breaches").Select(row => row.Verdict.Label);

    private static async Task<OpsHealthView> ReadViewAsync(ErrorRateAnswers server) =>
        (await new OpsHealthDataSource(server.HealthClient()).GetSnapshotAsync()).Value!;

    private static IRenderedComponent<OperateHealthPage> RenderHealth(BunitContext context, string answer)
    {
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddSingleton<IOpsHealthDataSource>(new OpsHealthDataSource(new ErrorRateAnswers(answer).HealthClient()));
        var page = context.Render<OperateHealthPage>();
        page.WaitForElement("[data-trend-grid]");
        return page;
    }

    private static IRenderedComponent<OperateMetricsPage> RenderMetrics(BunitContext context, string answer)
    {
        context.Services.AddSingleton<IOperateMetricsDataSource>(new OperateMetricsDataSource(new ErrorRateAnswers(answer).MetricsClient()));
        var page = context.Render<OperateMetricsPage>();
        page.WaitForElement("[data-kpi='metrics-resilience']");
        return page;
    }

    private static string Update(int position, ErrorRateAnswers server) =>
        $"id: admin:{position}\nevent: OpsHealthSnapshot\ndata: {server.Snapshot}\n\n";

    private sealed class CurrentAuthority : IConsoleAuthorityBindingValidator
    {
        public Task<string?> CaptureAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>("binding-1");

        public Task<bool> IsCurrentAsync(string binding, CancellationToken cancellationToken = default) => Task.FromResult(true);
    }
}
