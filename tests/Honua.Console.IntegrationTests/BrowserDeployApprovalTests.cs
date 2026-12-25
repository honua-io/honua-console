using Bunit;
using Honua.Console.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Honua.Console.Shell.Components;
using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Honua.Console.TestFixtures;
using Honua.Console.Web.Runtime;

namespace Honua.Console.IntegrationTests;

public sealed partial class BrowserDeployApprovalTests
{
    private const string Unanswered = "The server gave no usable answer, so it is not known whether the request was carried out.";
    private static readonly Uri Api = new("https://honua.example/");
    private static readonly Uri App = new("https://honua.example/console/");

    [Fact]
    public async Task ReviewDoesNotSubmitAndExplicitDecisionUsesCookieCsrfAndCapability()
    {
        var session = Session();
        var server = new ReviewServer();
        var client = Client(session, server);
        var opened = await client.OpenSubmitReviewAsync("deploy-1");
        Assert.True(opened.IsAllowed, opened.Message);
        Assert.Single(server.Requests);
        Assert.Equal("reviewed-revision", opened.Value!.Operation.DesiredRevision);
        Assert.DoesNotContain("issued-capability", opened.Value.ToString());

        var result = await client.SubmitAsync(opened.Value, "Reviewed");
        Assert.True(result.IsAllowed, result.Message);
        Assert.Equal("Submitted", result.Value!.RawStatus);
        var decision = server.Requests[1];
        Assert.Equal("POST /api/v1/admin/deploy/operations/deploy-1/submit", decision.Line);
        Assert.Equal("issued-capability", decision.Capability);
        Assert.Equal("issued-csrf", decision.Csrf);
        Assert.All(server.Requests, r => { Assert.Null(r.Authorization); Assert.Null(r.ApiKey); });
        Assert.False((await client.SubmitAsync(opened.Value, null)).IsAllowed);
        Assert.Equal(2, server.Requests.Count);
    }

    [Theory]
    [InlineData("missing-csrf", "The API has not issued a CSRF token. Sign in again before making changes.")]
    [InlineData("changed-session", "The Console session changed. Refresh before making another request.")]
    public async Task MissingCsrfOrChangedSessionPreventsDecision(string failure, string reason)
    {
        var session = Session(failure == "missing-csrf" ? null : "issued-csrf");
        var server = new ReviewServer();
        var client = Client(session, server);
        var opened = await client.OpenSubmitReviewAsync("deploy-1");
        Assert.True(opened.IsAllowed, opened.Message);
        if (failure == "changed-session") session.Set(Principal("another-human"), new ConsoleSessionCredentials(CsrfToken: "other-csrf"));

        Assert.Equal($"The request was not sent. {reason}", (await client.SubmitAsync(opened.Value!, null)).Message);
        Assert.Single(server.Requests);
    }

    [Fact]
    public async Task ChangedOperationRequiresNewReviewWithoutAutomaticRetry()
    {
        var server = new ReviewServer { DecisionStatus = HttpStatusCode.Conflict };
        var client = Client(Session(), server);
        var opened = await client.OpenSubmitReviewAsync("deploy-1");
        var result = await client.SubmitAsync(opened.Value!, null);
        Assert.False(result.IsAllowed);
        Assert.Contains("Review the deployment again", result.Message);
        Assert.Equal(2, server.Requests.Count);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "Human approval required")]
    [InlineData(HttpStatusCode.Conflict, "The plan changed after the review.")]
    public async Task RefusedDecisionShowsTheReasonOfTheServer(HttpStatusCode status, string reason)
    {
        var result = await DecideAsync(() => new HttpResponseMessage(status)
        {
            Content = new StringContent(JsonSerializer.Serialize(new { title = "Refused", detail = reason }), Encoding.UTF8, "application/problem+json"),
        });

        Assert.Equal(reason, result.Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.GatewayTimeout)]
    [InlineData(HttpStatusCode.RequestTimeout)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.InsufficientStorage)]
    public Task GatewayFailureOfADecisionIsNotARefusal(HttpStatusCode status) =>
        AssertUnansweredAsync(() => new HttpResponseMessage(status));

    [Fact]
    public Task LostAnswerOfADecisionIsNotARefusal() =>
        AssertUnansweredAsync(() => throw new HttpRequestException("connection reset"));

    [Fact]
    public Task DecisionWhoseAnswerBreaksOffIsNotARefusal() =>
        AssertUnansweredAsync(() => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new BrokenStream()) });

    [Fact]
    public Task TimedOutDecisionIsNotARefusal() =>
        AssertUnansweredAsync(() => throw new TaskCanceledException("timeout"));

    [Fact]
    public async Task DecisionAnsweredAfterTheSessionChangedIsNotARefusal()
    {
        var session = Session();
        var client = Client(session, new ReviewServer
        {
            Decision = () =>
            {
                session.Set(Principal("another-human"), new ConsoleSessionCredentials(CsrfToken: "other-csrf"));
                return new HttpResponseMessage(HttpStatusCode.OK);
            },
        });
        var opened = await client.OpenSubmitReviewAsync("deploy-1");

        Assert.Equal(Unanswered, (await client.SubmitAsync(opened.Value!, null)).Message);
    }

    [Theory]
    [InlineData("rollback", Unanswered)]
    [InlineData("promote", Unanswered)]
    [InlineData("converge", Unanswered)]
    [InlineData("track", "The Console session changed before the answer arrived, so the answer was not used. Read it again.")]
    public async Task AnswerThatTheTransportReplacedIsNotShownAsTheServersOwn(string action, string message) =>
        Assert.Equal(message, await SendAsync(action, Session(), new ReplacingTransport()));

    [Theory]
    [InlineData("rollback")]
    [InlineData("promote")]
    [InlineData("converge")]
    public async Task ChangeThatTheTransportRefusedSaysThatItWasNotSent(string action)
    {
        var transport = new ReplacingTransport();

        Assert.Equal(
            "The request was not sent. The API has not issued a CSRF token. Sign in again before making changes.",
            await SendAsync(action, Session(csrfToken: null), transport));
        Assert.Equal(0, transport.Changes);
    }

    private static async Task<string> SendAsync(string action, ConsoleBrowserSession session, ReplacingTransport transport)
    {
        var client = Client(session, transport);
        return action switch
        {
            "rollback" => (await client.RollbackAsync("deploy-1", null)).Message,
            "promote" => (await client.PromoteAsync("deploy-1", null)).Message,
            "track" => (await client.GetOperationAsync("deploy-1")).Message,
            _ => (await new HttpConsoleDeployOperationsClient(Http(session, transport), LiveProfile()).ConvergeAsync()).Message,
        };
    }

    // Has no review route, and marks every other answer the way the transport does when the session changed meanwhile.
    private sealed class ReplacingTransport : HttpMessageHandler
    {
        public int Changes { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath.Contains("/approval-review/", StringComparison.Ordinal))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            }

            if (request.Method != HttpMethod.Get) Changes++;
            request.Options.Set(ConsoleWriteOutcome.Unverified, true);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Conflict));
        }
    }

    private static async Task AssertUnansweredAsync(Func<HttpResponseMessage> decision) =>
        Assert.Equal(Unanswered, (await DecideAsync(decision)).Message);

    private static async Task<OperateSectionResult<DeployOperationProposal>> DecideAsync(Func<HttpResponseMessage> decision)
    {
        var client = Client(Session(), new ReviewServer { Decision = decision });
        var opened = await client.OpenSubmitReviewAsync("deploy-1");
        var result = await client.SubmitAsync(opened.Value!, null);
        Assert.False(result.IsAllowed);
        return result;
    }

    [Theory]
    [InlineData(-1, HttpStatusCode.OK)]
    [InlineData(5, HttpStatusCode.NotFound)]
    public async Task ExpiredOrUnavailableReviewDoesNotOfferApproval(int lifetimeMinutes, HttpStatusCode status)
    {
        var server = new ReviewServer { LifetimeMinutes = lifetimeMinutes, ReviewStatus = status };
        var result = await Client(Session(), server).OpenSubmitReviewAsync("deploy-1");
        Assert.False(result.IsAllowed);
        Assert.Single(server.Requests);
    }

    [Fact]
    public void PanelDisplaysReviewedOperationBeforeSeparateApproval()
    {
        var server = new ReviewServer();
        using var context = new BunitContext();
        context.Services.AddSingleton<IConsoleDeployApprovalClient>(Client(Session(), server));
        var panel = context.Render<OperateDeploymentApprovalPanel>(p => p
            .Add(x => x.OperationId, "deploy-1").Add(x => x.PollInterval, (TimeSpan?)null));
        panel.WaitForAssertion(() => Assert.Contains("original-revision", panel.Markup));
        panel.Find("button.console-button").Click();
        panel.WaitForAssertion(() => Assert.Contains("reviewed-revision", panel.Markup));
        Assert.Contains("Approve &amp; submit", panel.Markup);
        Assert.Equal(2, server.Requests.Count);
        Assert.All(server.Requests, r => Assert.StartsWith("GET ", r.Line));
        panel.Find("button.console-button").Click();
        panel.WaitForAssertion(() => Assert.Equal("The deployment is submitted.", panel.Find(".operate-deploy-action-message").TextContent.Trim()));
        Assert.Equal(3, server.Requests.Count);
        Assert.StartsWith("POST ", server.Requests[2].Line);
    }

    private static ConsoleBrowserSession Session(string? csrfToken = "issued-csrf")
    {
        var session = new ConsoleBrowserSession();
        session.Set(Principal("human"), new ConsoleSessionCredentials(CsrfToken: csrfToken));
        return session;
    }

    private static ClaimsPrincipal Principal(string id) => new(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, id)], "test"));

    private static HttpConsoleDeployApprovalClient Client(ConsoleBrowserSession session, HttpMessageHandler server, InMemoryConsoleEnvironmentProfileStore? profiles = null) =>
        new(Http(session, server), profiles ?? LiveProfile(), new InMemoryConsoleAccountSessionStore(), "unused-admin-key",
            new BrowserOperatorBearerProvider(session, Api), authority: new BrowserAuthorityBindingValidator(session, Api));

    private static HttpClient Http(ConsoleBrowserSession session, HttpMessageHandler server) =>
        new(new BrowserApiHandler(new BrowserApiOrigins(Api, App), session, BrowserApiAccess.Authenticated)
        {
            InnerHandler = server,
        })
        {
            BaseAddress = Api,
        };

    private static InMemoryConsoleEnvironmentProfileStore LiveProfile() => new(
        [new ConsoleEnvironmentProfile { Id = "live", ServerBaseUri = Api }], activeProfileId: "live");

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task AuthorityChangedWhileReadingBodyCannotCompleteReviewOrDecision(bool deciding, bool changeProfile)
    {
        var session = Session();
        var server = new ReviewServer();
        var profiles = new InMemoryConsoleEnvironmentProfileStore(
            [new ConsoleEnvironmentProfile { Id = "live", ServerBaseUri = Api },
             new ConsoleEnvironmentProfile { Id = "other", ServerBaseUri = Api }], activeProfileId: "live");
        var client = Client(session, server, profiles);
        var review = deciding ? (await client.OpenSubmitReviewAsync("deploy-1")).Value : null;
        server.BeforeBody = () =>
        {
            if (changeProfile) profiles.ActivateProfileAsync("other").GetAwaiter().GetResult();
            else session.Set(Principal("another-human"), new ConsoleSessionCredentials(CsrfToken: "other-csrf"));
        };
        var allowed = deciding
            ? (await client.SubmitAsync(review!, null)).IsAllowed
            : (await client.OpenSubmitReviewAsync("deploy-1")).IsAllowed;
        Assert.False(allowed);
        Assert.Equal(deciding ? 2 : 1, server.Requests.Count);
    }

    // Delay until deserialization starts, after the transport has checked response headers.
    private sealed class DelayedContent(string json, Action beforeBody) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            beforeBody();
            return stream.WriteAsync(Encoding.UTF8.GetBytes(json)).AsTask();
        }

        protected override bool TryComputeLength(out long length) { length = 0; return false; }
    }

    private sealed record Seen(string Line, string? Capability, string? Csrf, string? Authorization, string? ApiKey);

    private sealed class ReviewServer : HttpMessageHandler
    {
        public List<Seen> Requests { get; } = [];
        public int LifetimeMinutes { get; init; } = 5;
        public Action? BeforeBody { get; set; }
        public HttpStatusCode ReviewStatus { get; init; } = HttpStatusCode.OK;
        public HttpStatusCode DecisionStatus { get; init; } = HttpStatusCode.OK;
        public Func<HttpResponseMessage>? Decision { get; init; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string? Header(string name) => request.Headers.TryGetValues(name, out var values) ? values.Single() : null;
            Requests.Add(new($"{request.Method} {request.RequestUri!.AbsolutePath}", Header("X-Honua-Approval-Capability"),
                Header("X-Honua-CSRF"), Header("Authorization"), Header("X-API-Key")));
            var reading = request.Method == HttpMethod.Get;
            if (!reading && Decision is { } decide)
            {
                return Task.FromResult(decide());
            }

            var reviewing = reading && request.RequestUri.AbsolutePath.EndsWith("/approval-review/submit", StringComparison.Ordinal);
            var operation = new
            {
                operationId = "deploy-1",
                kind = "Deploy",
                status = reading ? "AwaitingApproval" : "Submitted",
                target = new { desiredRevision = reviewing || !reading ? "reviewed-revision" : "original-revision" }
            };
            object body = reviewing ? new
            {
                operation,
                action = "submit",
                review = new
                {
                    tenantId = "tenant-a",
                    proposalId = "deploy-1",
                    proposalVersion = 3,
                    planHash = "plan-3",
                    capability = "issued-capability",
                    expiresAt = DateTimeOffset.UtcNow.AddMinutes(LifetimeMinutes)
                }
            } : operation;
            return Task.FromResult(new HttpResponseMessage(reviewing ? ReviewStatus : DecisionStatus)
            { Content = new DelayedContent(JsonSerializer.Serialize(body), () => BeforeBody?.Invoke()) });
        }
    }
}
