using System.Net;
using System.Text.Json;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Honua.Console.TestFixtures;

namespace Honua.Console.Shell.Tests;

public sealed class DeployOperationsClientAnswerTests
{
    private const string Unanswered = "The server gave no usable answer, so it is not known whether the request was carried out.";
    private const string UnreadPreflight = "The honua-server deploy preflight API is unreachable or returned an unreadable response.";
    private static readonly TimeSpan ShortLimit = TimeSpan.FromMilliseconds(50);

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "No release manifest is loaded.")]
    [InlineData(HttpStatusCode.Conflict, "A convergence is already running.")]
    public async Task Converge_ShowsWhyTheServerRefused(HttpStatusCode status, string reason)
    {
        var client = Client(ScriptedHttpHandler.Returning(status, JsonSerializer.Serialize(new { detail = reason })));

        var result = await client.ConvergeAsync();

        Assert.Equal((OperateSectionStatus.Unavailable, reason), (result.Status, result.Message));
    }

    [Fact]
    public async Task Converge_ThatTheServerDoesNotOffer_IsNotReportedAsUnanswered()
    {
        var result = await Client(ScriptedHttpHandler.Returning(HttpStatusCode.NotImplemented)).ConvergeAsync();

        Assert.Equal(OperateSectionStatus.Unsupported, result.Status);
        Assert.NotEqual(Unanswered, result.Message);
    }

    [Fact]
    public async Task Converge_ThatTimesOut_LeavesOpenWhetherItWasCarriedOut()
    {
        var result = await Client(ScriptedHttpHandler.WaitingForCancellation(), ShortLimit).ConvergeAsync();

        Assert.Equal((OperateSectionStatus.Unavailable, Unanswered), (result.Status, result.Message));
    }

    [Fact]
    public async Task Read_ThatTimesOut_IsAFailedRead()
    {
        var result = await Client(ScriptedHttpHandler.WaitingForCancellation(), ShortLimit).GetPreflightAsync();

        Assert.Equal((OperateSectionStatus.Unavailable, UnreadPreflight), (result.Status, result.Message));
    }

    [Fact]
    public async Task Converge_WhoseAnswerBreaksOff_LeavesOpenWhetherItWasCarriedOut()
    {
        var result = await Client(BreakingOff()).ConvergeAsync();

        Assert.Equal((OperateSectionStatus.Unavailable, Unanswered), (result.Status, result.Message));
    }

    [Fact]
    public async Task Read_WhoseAnswerBreaksOff_IsAFailedRead()
    {
        var result = await Client(BreakingOff()).GetPreflightAsync();

        Assert.Equal((OperateSectionStatus.Unavailable, UnreadPreflight), (result.Status, result.Message));
    }

    private static ScriptedHttpHandler BreakingOff() => new(_ => Task.FromResult(
        new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new BrokenStream()) }));

    private static HttpConsoleDeployOperationsClient Client(ScriptedHttpHandler server, TimeSpan? limit = null)
    {
        var profile = new ConsoleEnvironmentProfile
        {
            Id = "live",
            DisplayName = "Live Server Alpha",
            ServerBaseUri = new Uri("https://server.example"),
            UpdatedAt = DateTimeOffset.UnixEpoch,
        };
        return new(
            new HttpClient(server) { Timeout = limit ?? TimeSpan.FromSeconds(30) },
            new InMemoryConsoleEnvironmentProfileStore([profile], activeProfileId: profile.Id));
    }
}
