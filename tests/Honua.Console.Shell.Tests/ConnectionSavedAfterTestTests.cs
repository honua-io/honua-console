using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Tests;

public sealed class ConnectionSavedAfterTestTests
{
    private const string ConnectionId = "44444444-0000-4000-8000-000000000004";
    private const string OtherConnectionId = "55555555-0000-4000-8000-000000000005";
    private const string SavedAfterTest = "[data-connection-saved-after-test]";

    [Fact]
    public void ASaveAfterAPassedTestNoLongerShowsThatResultAsCurrent()
    {
        using var ctx = new BunitContext();
        var page = Open(ctx, new TimedConnectionServer());
        AssertPassed(page);

        SaveAnotherHost(page);

        AssertSavedAfterTest(page);
        Assert.Contains("passed, before the settings were saved", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void AReloadAfterASaveStillSaysThatTheSettingsAreNewerThanTheTest()
    {
        var server = new TimedConnectionServer();
        using var ctx = new BunitContext();
        SaveAnotherHost(Open(ctx, server));

        using var reloaded = new BunitContext();

        AssertSavedAfterTest(Open(reloaded, server));
    }

    [Fact]
    public void ATestAfterTheSaveIsCurrentAgain()
    {
        using var ctx = new BunitContext();
        var page = Open(ctx, new TimedConnectionServer());
        SaveAnotherHost(page);

        page.Find("[data-connection-test]").Click();

        page.WaitForAssertion(() => AssertPassed(page));
    }

    [Fact]
    public void ATestIsCurrentAgainAlsoWhileAnotherEditIsOpen()
    {
        using var ctx = new BunitContext();
        var page = Open(ctx, new TimedConnectionServer());
        SaveAnotherHost(page);
        page.Find("[data-edit-description]").Change("Typed after the save");

        page.Find("[data-connection-test]").Click();

        page.WaitForAssertion(() => AssertPassed(page));
        Assert.Equal("Typed after the save", page.Find("[data-edit-description]").GetAttribute("value"));
    }

    [Fact]
    public void AFailedTestFromBeforeTheSaveIsMarkedToo()
    {
        using var ctx = new BunitContext();
        var page = Open(ctx, new TimedConnectionServer { Health = "Unhealthy" });
        Assert.Equal("Failed", Status(page));

        SaveAnotherHost(page);

        AssertSavedAfterTest(page);
    }

    [Fact]
    public void AConnectionThatWasNeverTestedStaysUntestedAfterASave()
    {
        using var ctx = new BunitContext();
        var page = Open(ctx, new TimedConnectionServer { Health = "Unknown", LastTest = null });

        SaveAnotherHost(page);

        Assert.Equal("Untested", Status(page));
        Assert.Empty(page.FindAll(SavedAfterTest));
    }

    [Fact]
    public void ASaveWhoseSettingsCannotBeReadAgainStillMarksTheTestAsOlder()
    {
        var server = new TimedConnectionServer();
        using var ctx = new BunitContext();
        var page = Open(ctx, server);
        server.DetailUnavailable = true;

        SaveAnotherHost(page);

        page.WaitForAssertion(() => AssertSavedAfterTest(page));
    }

    [Fact]
    public void ATestAfterTheSaveWhoseSettingsCannotBeReadSaysSo()
    {
        var server = new TimedConnectionServer();
        using var ctx = new BunitContext();
        var page = Open(ctx, server);
        SaveAnotherHost(page);
        server.DetailUnavailable = true;

        page.Find("[data-connection-test]").Click();

        page.WaitForAssertion(() => Assert.Contains("could not read whether the settings were saved after it", page.Markup, StringComparison.Ordinal));
        Assert.Equal("Passed", Status(page));
        Assert.Empty(page.FindAll(SavedAfterTest));
    }

    [Fact]
    public void ASaveRemovesTheAnswerOfTheTestBeforeIt()
    {
        using var ctx = new BunitContext();
        var page = Open(ctx, new TimedConnectionServer());
        page.Find("[data-connection-test]").Click();
        Assert.Contains("Connection test passed", page.WaitForElement("[data-connection-test-result]").TextContent, StringComparison.Ordinal);

        SaveAnotherHost(page);

        Assert.Empty(page.FindAll("[data-connection-test-result]"));
    }

    [Fact]
    public async Task ATestCannotStartDuringASave()
    {
        var answer = new TaskCompletionSource();
        using var ctx = new BunitContext();
        var page = Open(ctx, new TimedConnectionServer { SaveMayFinish = answer.Task });
        page.Find("[data-connection-edit-toggle]").Click();
        page.Find("[data-edit-host]").Change("other.internal");

        var save = page.Find("[data-connection-edit-save]").ClickAsync(new());

        Assert.True(page.Find("[data-connection-test]").HasAttribute("disabled"));
        answer.SetResult();
        await save;
        Assert.False(page.Find("[data-connection-test]").HasAttribute("disabled"));
    }

    [Fact]
    public async Task ASaveThatIsStillRunningDoesNotLockTheNextConnection()
    {
        var answer = new TaskCompletionSource();
        using var ctx = new BunitContext();
        var page = Open(ctx, new TimedConnectionServer { SaveMayFinish = answer.Task });
        page.Find("[data-connection-edit-toggle]").Click();
        page.Find("[data-edit-host]").Change("other.internal");
        var save = page.Find("[data-connection-edit-save]").ClickAsync(new());

        page.Render(parameters => parameters.Add(p => p.ConnectionId, OtherConnectionId));

        page.WaitForAssertion(() => AssertUnlocked(page));
        answer.SetResult();
        await save;
        AssertUnlocked(page);
    }

    [Fact]
    public async Task ASaveCannotStartDuringATest()
    {
        var answer = new TaskCompletionSource();
        using var ctx = new BunitContext();
        var page = Open(ctx, new TimedConnectionServer { TestMayFinish = answer.Task });
        page.Find("[data-connection-edit-toggle]").Click();

        var test = page.Find("[data-connection-test]").ClickAsync(new());

        Assert.True(page.Find("[data-connection-edit-save]").HasAttribute("disabled"));
        answer.SetResult();
        await test;
        Assert.False(page.Find("[data-connection-edit-save]").HasAttribute("disabled"));
    }

    private static void AssertUnlocked(IRenderedComponent<OperateConnectionDetailPage> page)
    {
        Assert.Equal(OtherConnectionId, page.Find("[data-connection-loaded]").GetAttribute("data-connection-id"));
        Assert.False(page.Find("[data-connection-test]").HasAttribute("disabled"));
        Assert.False(page.Find("[data-connection-edit-toggle]").HasAttribute("disabled"));
    }

    private static void AssertPassed(IRenderedComponent<OperateConnectionDetailPage> page)
    {
        Assert.Equal("Passed", Status(page));
        Assert.Empty(page.FindAll(SavedAfterTest));
        Assert.Contains("The latest connection test passed", page.Markup, StringComparison.Ordinal);
    }

    private static void AssertSavedAfterTest(IRenderedComponent<OperateConnectionDetailPage> page)
    {
        Assert.Equal("Not tested since last save", Status(page));
        Assert.Contains("saved after the last test", page.Find(SavedAfterTest).TextContent, StringComparison.Ordinal);
        Assert.DoesNotContain("The latest connection test passed", page.Markup, StringComparison.Ordinal);
    }

    private static string Status(IRenderedComponent<OperateConnectionDetailPage> page) =>
        page.Find("[data-connection-status]").TextContent;

    private static void SaveAnotherHost(IRenderedComponent<OperateConnectionDetailPage> page)
    {
        page.Find("[data-connection-edit-toggle]").Click();
        page.Find("[data-edit-host]").Change("other.internal");
        page.Find("[data-connection-edit-save]").Click();
        page.WaitForElement("[data-connection-edit-result].console-state-success");
    }

    private static IRenderedComponent<OperateConnectionDetailPage> Open(BunitContext ctx, TimedConnectionServer server)
    {
        var client = new HonuaAdminOperateHttpClient(new HttpClient(server, disposeHandler: false), new(new Uri("https://server.example")));
        ctx.Services.AddSingleton<IOperateTransitionDataSource>(new HonuaServerOperateTransitionDataSource(client));
        ctx.Services.AddSingleton<IConsoleConnectionCreateOperation>(new HonuaServerConsoleConnectionCreateOperation(client));
        var page = ctx.Render<OperateConnectionDetailPage>(p => p.Add(x => x.ConnectionId, ConnectionId));
        page.WaitForElement("[data-connection-edit-toggle]");
        return page;
    }

    // As on the server, a save changes updatedAt and keeps the health result, and a test changes only the health fields.
    private sealed class TimedConnectionServer : HttpMessageHandler
    {
        private DateTimeOffset _clock = DateTimeOffset.Parse("2026-12-01T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture);
        private DateTimeOffset _updatedAt;

        public TimedConnectionServer()
        {
            _updatedAt = _clock;
            LastTest = Tick();
        }

        public string Health { get; set; } = "Healthy";

        public DateTimeOffset? LastTest { get; set; }

        public bool DetailUnavailable { get; set; }

        public Task SaveMayFinish { get; init; } = Task.CompletedTask;

        public Task TestMayFinish { get; init; } = Task.CompletedTask;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Put) await SaveMayFinish;
            if (request.Method == HttpMethod.Post) await TestMayFinish;
            return Answer(request);
        }

        private HttpResponseMessage Answer(HttpRequestMessage request)
        {
            var path = request.RequestUri!.AbsolutePath.TrimEnd('/');
            if (request.Method == HttpMethod.Put)
            {
                _updatedAt = Tick();
                return Data(Summary());
            }

            if (path.EndsWith("/test", StringComparison.Ordinal))
            {
                (Health, LastTest) = ("Healthy", Tick());
                return Data(new JsonObject { ["connectionId"] = ConnectionId, ["isHealthy"] = true });
            }

            if (path.EndsWith("/connections", StringComparison.Ordinal)) return Data(new JsonArray(Summary(), OtherSummary()));
            return path.EndsWith(ConnectionId, StringComparison.Ordinal) && !DetailUnavailable
                ? Data(Detail())
                : new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        private DateTimeOffset Tick() => _clock = _clock.AddMinutes(1);

        private JsonObject Detail()
        {
            var detail = Summary();
            detail["updatedAt"] = _updatedAt;
            return detail;
        }

        private JsonObject OtherSummary()
        {
            var other = Summary();
            other["connectionId"] = OtherConnectionId;
            return other;
        }

        private JsonObject Summary() => new()
        {
            ["connectionId"] = ConnectionId,
            ["name"] = "parcels",
            ["host"] = "db.internal",
            ["port"] = 5432,
            ["databaseName"] = "parcels",
            ["username"] = "reader",
            ["provider"] = "postgis",
            ["sslMode"] = "Require",
            ["isActive"] = true,
            ["healthStatus"] = Health,
            ["lastHealthCheck"] = LastTest
        };

        private static HttpResponseMessage Data(JsonNode data) => new(HttpStatusCode.OK)
        {
            Content = new StringContent(new JsonObject { ["success"] = true, ["data"] = data }.ToJsonString(), Encoding.UTF8, "application/json")
        };
    }
}
