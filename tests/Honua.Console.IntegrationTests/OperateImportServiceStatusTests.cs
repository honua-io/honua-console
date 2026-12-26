using Bunit;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed class OperateImportServiceStatusTests
{
    private const string SourceInput = "input[placeholder^='https://']";
    private const string Stopped = "[data-import-status-stopped]";
    private const string CheckAgain = "[data-import-status-resume]";

    [Fact]
    public void DiscoveryWarningsAreListedAndTheResultIsNotShownAsComplete()
    {
        using var ctx = new BunitContext().AddConsoleNotifications();
        var page = Discover(ctx, new ScriptedSource { Warnings = ["Folder 'Water' could not be read."] });

        Assert.Contains("Folder 'Water' could not be read.", page.Find("[data-discovery-warnings]").TextContent, StringComparison.Ordinal);
        Assert.Contains("console-state-warning", page.Find("[data-discovery-result]").ClassList);
        Assert.Contains("Service discovered with warnings", page.Find("[data-discovery-result]").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void DiscoveryWithoutWarningsIsASuccess()
    {
        using var ctx = new BunitContext().AddConsoleNotifications();
        var page = Discover(ctx, new ScriptedSource());

        Assert.Contains("console-state-success", page.Find("[data-discovery-result]").ClassList);
        Assert.Empty(page.FindAll("[data-discovery-warnings]"));
    }

    [Fact]
    public void OneOfTwoServicesWithTheSameNameIsImportedUnderTheNameShownForIt()
    {
        using var ctx = new BunitContext().AddConsoleNotifications();
        var source = new ScriptedSource();
        var page = Discover(ctx, source);

        Import(page);

        var shown = page.FindAll("[data-target-service]").Select(name => name.TextContent).ToArray();
        Assert.Equal(2, shown.Distinct().Count());
        Assert.Single(page.FindAll("[data-shared-names]"));
        var request = Assert.Single(source.Requests);
        Assert.Equal(shown[0], request.ServiceName);
        Assert.Equal($"imp_roads_lines_{shown[0]["imp_roads_".Length..]}_1", request.TableName);
    }

    [Fact]
    public void CheckAgainReadsTheStatusOfTheSameJobs()
    {
        using var ctx = new BunitContext().AddConsoleNotifications();
        var source = new ScriptedSource { FailingJobs = ["job-1"] };
        var page = Discover(ctx, source);
        Import(page);
        WaitFor(page, () => Assert.Contains("could not be read several times", page.Find(Stopped).TextContent, StringComparison.Ordinal));
        Assert.DoesNotContain("retrying", page.Find("[data-import-job]").TextContent, StringComparison.Ordinal);

        source.FailingJobs = [];
        page.Find(CheckAgain).Click();

        WaitFor(page, () => Assert.Contains("Completed", page.Find("[data-import-job]").TextContent, StringComparison.Ordinal));
        Assert.Empty(page.FindAll(Stopped));
        Assert.Single(source.Requests);
    }

    [Fact]
    public void OnlyTheJobWhoseStatusWasNotReadIsMarked()
    {
        using var ctx = new BunitContext().AddConsoleNotifications();
        var source = new ScriptedSource { FailingJobs = ["job-2"] };
        var page = Discover(ctx, source);
        page.FindAll("[data-layer-checkbox]")[1].Change(true);

        Import(page);

        WaitFor(page, () => Assert.Single(page.FindAll(Stopped)));
        var rows = page.FindAll("[data-import-job]");
        Assert.DoesNotContain("Status not read", rows[0].TextContent, StringComparison.Ordinal);
        Assert.Contains("Status not read", rows[1].TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void ARefusedImportAfterTheChecksStoppedRemovesTheirNotice()
    {
        using var ctx = new BunitContext().AddConsoleNotifications();
        var source = new ScriptedSource { FailingJobs = ["job-1"] };
        var page = Discover(ctx, source);
        Import(page);
        WaitFor(page, () => Assert.Single(page.FindAll(Stopped)));

        source.Start = new() { State = "Conflict", Detail = "The table exists." };
        page.Find("[data-import-selected]").Click();

        page.WaitForAssertion(() => Assert.Contains("Failed to queue", page.Find("[data-import-job]").TextContent, StringComparison.Ordinal));
        Assert.Empty(page.FindAll(Stopped));
    }

    [Fact]
    public void AnOpenAnswerToTheStartIsNotCalledAFailure()
    {
        using var ctx = new BunitContext().AddConsoleNotifications();
        var page = Discover(ctx, new ScriptedSource { Start = new() { State = "Unavailable", Unconfirmed = true } });

        Import(page);

        var row = page.Find("[data-import-job]");
        Assert.Contains("Not confirmed", row.TextContent, StringComparison.Ordinal);
        Assert.DoesNotContain("Failed", row.TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CheckAgainReadsOneStatusAtATime()
    {
        using var ctx = new BunitContext().AddConsoleNotifications();
        var source = new ScriptedSource { FailingJobs = ["job-1"] };
        var page = Discover(ctx, source);
        Import(page);
        WaitFor(page, () => Assert.Single(page.FindAll(CheckAgain)));
        var answer = new TaskCompletionSource();
        source.StatusMayAnswer = answer.Task;
        var readsBefore = source.StatusReads;

        page.Find(CheckAgain).Click();
        WaitFor(page, () => Assert.Empty(page.FindAll(CheckAgain)));
        Assert.True(SpinWait.SpinUntil(() => source.StatusReads > readsBefore, TimeSpan.FromSeconds(10)));
        await Task.Delay(100);

        Assert.Equal(readsBefore + 1, source.StatusReads);
        answer.SetResult();
    }

    private static IRenderedComponent<OperateImportServicePage> Discover(BunitContext ctx, ScriptedSource source)
    {
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton<IConsoleServiceImportOperation>(source);
        var page = ctx.Render<OperateImportServicePage>(parameters => parameters.Add(p => p.StatusReadInterval, TimeSpan.FromMilliseconds(10)));
        page.Find(SourceInput).Input("https://source.example/rest/services");
        page.Find("button.console-button").Click();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("[data-layer-checkbox]")));
        return page;
    }

    private static void Import(IRenderedComponent<OperateImportServicePage> page)
    {
        page.FindAll("[data-layer-checkbox]")[0].Change(true);
        page.Find("[data-import-selected]").Click();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("[data-import-job]")));
    }

    private static void WaitFor(IRenderedComponent<OperateImportServicePage> page, Action assertion) =>
        page.WaitForAssertion(assertion, TimeSpan.FromSeconds(10));

    private sealed class ScriptedSource : IConsoleServiceImportOperation
    {
        private int _statusReads;

        public IReadOnlyList<string> Warnings { get; init; } = [];
        public string[] FailingJobs { get; set; } = [];
        public ConsoleServiceImportRun? Start { get; set; }
        public Task StatusMayAnswer { get; set; } = Task.CompletedTask;
        public int StatusReads => Volatile.Read(ref _statusReads);
        public List<ConsoleServiceImportRunRequest> Requests { get; } = [];

        public Task<ConsoleServiceImportResult> DiscoverAsync(
            string serviceUrl, ConsoleServiceImportAuth? auth = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ConsoleServiceImportResult
            {
                Succeeded = true,
                State = "Discovered",
                Warnings = Warnings,
                Services = [Roads("FeatureServer"), Roads("MapServer")],
            });

        public Task<ConsoleServiceImportRun> StartLayerImportAsync(
            ConsoleServiceImportRunRequest request, CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            return Task.FromResult(Start ?? new() { Succeeded = true, State = "Queued", JobId = $"job-{Requests.Count}" });
        }

        public async Task<ConsoleServiceImportJob> GetImportJobAsync(string jobId, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _statusReads);
            await StatusMayAnswer;
            return FailingJobs.Contains(jobId)
                ? new() { JobId = jobId, Status = "Unavailable", TransientFailure = true }
                : FailingJobs.Length > 0
                    ? new() { JobId = jobId, Status = "Running" }
                    : new() { JobId = jobId, Status = "Completed", Terminal = true, Succeeded = true };
        }

        private static ConsoleServiceImportService Roads(string type) => new()
        {
            ServiceName = "Roads",
            ServiceType = type,
            ServiceUrl = $"https://source.example/rest/services/Roads/{type}",
            Layers = [new ConsoleServiceImportLayer { LayerId = 1, Name = "Lines" }],
        };
    }
}
