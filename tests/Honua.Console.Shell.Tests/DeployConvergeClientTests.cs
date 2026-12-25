using System.Net;
using System.Text;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.Shell.Tests;

public sealed class DeployConvergeClientTests
{
    private const string Unanswered = "The server gave no usable answer, so it is not known whether the request was carried out.";

    [Fact]
    public async Task EachTargetShowsItsOwnOutcome()
    {
        var result = await ConvergeAsync(() => Json(HttpStatusCode.OK, """
            {"releaseVersion":"2026.1","converged":false,"targets":[
             {"targetId":"serving","outcome":"already-converged","lastAppliedRevision":"rev-9"},
             {"targetId":"worker-1","outcome":"operation-created","operationId":"op-1","proposalId":"prop-1","lastAppliedRevision":"rev-8"},
             {"targetId":"worker-2","outcome":"unknown-treated-divergent","operationId":"op-2"},
             {"targetId":"worker-3","outcome":"skipped-pinned"},
             {"targetId":"worker-4","outcome":"blocked","message":"No deploy backend is registered."},
             {"targetId":"worker-5","outcome":"failed","message":"See the log."},
             {"targetId":"worker-6","outcome":null},
             {"targetId":"worker-7","outcome":"blocked"}]}
            """));

        Assert.Equal(
            [
                ("serving", "already converged", "Nothing was changed."),
                ("worker-1", "proposal created", "A proposal was created. It runs only after it is approved in Approvals."),
                ("worker-2", "operation created", "An operation was created. This answer does not give its state."),
                ("worker-3", "skipped", "The target is pinned to another artifact."),
                ("worker-4", "blocked", "No deploy backend is registered."),
                ("worker-5", "unknown", "Console does not know the outcome \"failed\". See the log."),
                ("worker-6", "unknown", "The server reported no outcome."),
                ("worker-7", "blocked", "The server gave no reason."),
            ],
            result.Value!.Targets.Select(target => (target.TargetId, target.Outcome.Label, target.Outcome.Description)));
        Assert.Equal(["worker-5", "worker-6"], result.Value.Targets.Where(target => target.Outcome.IsNeutral).Select(target => target.TargetId));
        Assert.Equal(("prop-1", "op-1", "rev-8"), Ids(result.Value.Targets[1]));
    }

    [Fact]
    public async Task RefusalShowsTheReasonOfTheServer()
    {
        var result = await ConvergeAsync(() => Json(HttpStatusCode.Conflict, """{"title":"Conflict","detail":"Another convergence is running."}"""));

        Assert.Equal("Another convergence is running.", result.Message);
    }

    [Fact]
    public async Task FailureThatTheServerReportsKeepsItsReason()
    {
        var result = await ConvergeAsync(() => Json(
            HttpStatusCode.ServiceUnavailable, """{"title":"Service Unavailable","detail":"Deploy control is temporarily unavailable."}"""));

        Assert.Equal(
            "Deploy control is temporarily unavailable. Console cannot tell from this answer whether the request was carried out.",
            result.Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.GatewayTimeout)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task GatewayFailureIsNotARefusal(HttpStatusCode status) =>
        Assert.Equal(Unanswered, (await ConvergeAsync(() => new HttpResponseMessage(status))).Message);

    [Fact]
    public async Task TimeoutIsNotARefusal() =>
        Assert.Equal(Unanswered, (await ConvergeAsync(() => throw new TaskCanceledException("timeout"))).Message);

    private static (string?, string?, string?) Ids(PlatformReleaseConvergeTargetOutcomeView target) =>
        (target.ProposalId, target.OperationId, target.LastAppliedRevision);

    private static Task<OperateSectionResult<PlatformReleaseConvergeView>> ConvergeAsync(Func<HttpResponseMessage> answer)
    {
        var profile = new ConsoleEnvironmentProfile { Id = "live", ServerBaseUri = new Uri("https://server.example") };
        var profiles = new InMemoryConsoleEnvironmentProfileStore([profile], activeProfileId: profile.Id);
        return new HttpConsoleDeployOperationsClient(new HttpClient(new AnswerHandler(answer)), profiles).ConvergeAsync();
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private sealed class AnswerHandler(Func<HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(answer());
    }
}
