using System.Net;
using System.Text;
using System.Text.Json;
using Bunit;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed partial class BrowserDeployApprovalTests
{
    private const string Unclear = "Console cannot tell from this answer whether the request was carried out.";

    [Theory]
    [InlineData(HttpStatusCode.BadGateway, "Operation actuation failed (HttpRequestException).")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "Actuation returned, but terminal audit evidence could not be persisted.")]
    [InlineData(HttpStatusCode.GatewayTimeout, "The deploy backend did not answer in time.")]
    public async Task RollbackThatFailedOnTheWay_ShowsTheReasonOfTheServer(HttpStatusCode status, string reason)
    {
        var client = Client(Session(), new FailingRollbackServer(() => Problem(status, reason)));

        Assert.Equal($"{reason} {Unclear}", (await client.RollbackAsync("deploy-1", null)).Message);
    }

    [Fact]
    public async Task RollbackThatFailedOnTheWay_ShowsTheReasonAndTheStateThatWasReadAfterIt()
    {
        const string reason = "Operation actuation failed (HttpRequestException).";
        using var context = new BunitContext();
        context.JSInterop.SetupModule(ConsoleOverlayFocusTrap.ModulePath).Mode = JSRuntimeMode.Loose;
        var server = new FailingRollbackServer(() => Problem(HttpStatusCode.BadGateway, reason));
        context.Services.AddSingleton<IConsoleDeployApprovalClient>(Client(Session(), server));
        var panel = context.Render<OperateDeploymentApprovalPanel>(p => p
            .Add(x => x.OperationId, "deploy-1").Add(x => x.PollInterval, (TimeSpan?)null));
        panel.WaitForAssertion(() => Assert.NotNull(panel.Find("button.operate-deploy-rollback-button")));

        panel.Find("button.operate-deploy-rollback-button").Click();
        await panel.Find("button.console-button-danger").ClickAsync(new());

        panel.WaitForAssertion(() => Assert.Equal(
            $"{reason} {Unclear} The last state that was read is: rollback requested.",
            panel.Find(".operate-deploy-action-message").TextContent.Trim()));
        Assert.Contains("console-state-warning", panel.Find(".operate-deploy-action-message").ClassList);
        Assert.Empty(panel.FindAll("button.operate-deploy-rollback-button"));
        Assert.Equal(1, server.Rollbacks);
    }

    [Fact]
    public async Task DecisionThatFailedOnTheWay_ShowsTheReasonOfTheServer() =>
        Assert.Equal(
            $"Deploy control is temporarily unavailable. {Unclear}",
            (await DecideAsync(() => Problem(HttpStatusCode.ServiceUnavailable, "Deploy control is temporarily unavailable."))).Message);

    [Fact]
    public async Task ReadThatFailedWithoutAReason_IsNotAnUnansweredChange()
    {
        var client = Client(Session(), new FailingRollbackServer(() => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)) { ReadsFail = true });

        Assert.Equal(
            "The Honua server is temporarily unavailable. Try again in a moment.",
            (await client.GetOperationAsync("deploy-1")).Message);
    }

    [Fact]
    public async Task ReadThatFailedAtTheServer_ShowsOnlyItsReason()
    {
        const string reason = "Deploy control is temporarily unavailable.";
        var client = Client(Session(), new FailingRollbackServer(() => Problem(HttpStatusCode.BadGateway, reason)) { ReadsFail = true });

        Assert.Equal(reason, (await client.GetOperationAsync("deploy-1")).Message);
    }

    private static HttpResponseMessage Problem(HttpStatusCode status, string detail) => new(status)
    {
        Content = new StringContent(
            JsonSerializer.Serialize(new { type = "https://honua.io/problems/admin", title = "Error", status = (int)status, detail }),
            Encoding.UTF8,
            "application/problem+json"),
    };

    // Records the rollback before it answers with a failure, as the server does.
    private sealed class FailingRollbackServer(Func<HttpResponseMessage> failure) : HttpMessageHandler
    {
        public int Rollbacks { get; private set; }

        public bool ReadsFail { get; init; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var reading = request.Method == HttpMethod.Get;
            if (!reading) Rollbacks++;
            if (!reading || ReadsFail) return Task.FromResult(failure());

            var status = Rollbacks == 0 ? "Succeeded" : "RollbackRequested";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    JsonSerializer.Serialize(new { operationId = "deploy-1", kind = "Deploy", status }), Encoding.UTF8, "application/json"),
            });
        }
    }
}
