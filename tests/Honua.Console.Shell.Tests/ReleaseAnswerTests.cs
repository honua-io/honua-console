using System.Net;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Honua.Console.TestFixtures;

namespace Honua.Console.Shell.Tests;

public sealed class ReleaseAnswerTests
{
    private const string PackageId = "11111111-2222-3333-4444-555555555555";
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task ListAnswerWithoutAList_IsNotAnEmptyList()
    {
        var result = await Client(ScriptedHttpHandler.Returning(HttpStatusCode.OK, "{}")).GetReleaseProposalsAsync();

        Assert.Equal(
            (OperateSectionStatus.Unavailable, "The honua-server admin API returned an answer without a list of releases."),
            (result.Status, result.Message));
    }

    [Theory]
    [InlineData("", null)]
    [InlineData("\"status\":null,", null)]
    [InlineData("\"status\":\"something-new\",", "something-new")]
    public async Task ReleaseWithoutAKnownStatus_IsShownAsTheServerSentIt_NextToTheOthers(string status, string? expected)
    {
        var body = $$"""{"items":[{{{status}}"title":"First"},{"title":"Second","status":"staged"}],"limit":50}""";

        var releases = (await Client(ScriptedHttpHandler.Returning(HttpStatusCode.OK, body)).GetReleaseProposalsAsync()).Value!;

        Assert.Equal([("First", expected), ("Second", "staged")], releases.Select(release => (release.Title, release.PackageStatus)));
    }

    [Theory]
    [InlineData("")]
    [InlineData(",\"bindingState\":\"something-new\"")]
    public async Task TargetWithoutAKnownBindingState_IsNotShownAsBound(string bindingState)
    {
        var body = $$"""
            {"packageId":"{{PackageId}}","targetEnvironments":["prod","test"],"entries":[{"desiredMetadataRevision":7,"targetStates":[
             {"environment":"prod","currentMetadataRevision":7{{bindingState}}},
             {"environment":"test","currentMetadataRevision":7,"bindingState":"bound"}]}]}
            """;

        var detail = (await Client(ScriptedHttpHandler.Returning(HttpStatusCode.OK, body)).GetReleaseDetailAsync(PackageId)).Value!;

        Assert.Equal(["unknown", "aligned"], detail.EnvironmentMatrix.Select(cell => cell.DriftLabel));
    }

    [Fact]
    public async Task EntryWithUnknownWords_IsNotShownAsAMetadataChange()
    {
        var body = $$"""{"packageId":"{{PackageId}}","entries":[{"artifactKind":"something-new","changeClass":"something-new"}]}""";

        var detail = (await Client(ScriptedHttpHandler.Returning(HttpStatusCode.OK, body)).GetReleaseDetailAsync(PackageId)).Value!;

        var resource = Assert.Single(detail.Proposal.ChangedResources);
        Assert.Equal(("something-new", GitOpsChangeClass.Unknown), (resource.ResourceType, Assert.Single(resource.ChangeClasses)));
    }

    [Fact]
    public async Task AnswerThatStalls_IsAFailedReadAfterTheTimeLimit()
    {
        var stalled = new ScriptedHttpHandler(_ => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new StalledStream()) }));

        var result = await Client(stalled, TimeSpan.FromMilliseconds(50)).GetReleaseProposalsAsync().WaitAsync(Wait);

        Assert.Equal(OperateSectionStatus.Unavailable, result.Status);
    }

    [Theory]
    [InlineData("Pending", GitOpsCoordinatedStepStatus.Pending)]
    [InlineData("RollbackRequested", GitOpsCoordinatedStepStatus.Running)]
    [InlineData("SomethingNew", GitOpsCoordinatedStepStatus.Unknown)]
    [InlineData("", GitOpsCoordinatedStepStatus.Unknown)]
    public void CoordinatedStep_IsPendingOnlyWhenTheServerSaysSo(string status, GitOpsCoordinatedStepStatus expected)
    {
        var release = GitOpsReleaseMapper.MapCoordinatedRelease(new() { Steps = [new() { Step = "Backup", Status = status }] });

        Assert.Equal(expected, Assert.Single(release.Steps).Status);
    }

    [Theory]
    [InlineData("Failed", "console-state-danger")]
    [InlineData("ManualInterventionRequired", "console-state-danger")]
    [InlineData("Succeeded", "console-state-success")]
    public void CoordinatedRelease_HasTheColourOfItsStatus(string status, string expected)
    {
        var release = GitOpsReleaseMapper.MapCoordinatedRelease(new() { Status = status, RollbackReady = true });

        Assert.Equal(expected, GitOpsReleasePresentation.StateClass(release));
    }

    [Fact]
    public async Task ServerVersionWhoseAnswerBreaksOff_IsAFailedRead()
    {
        var result = await new HttpConsoleServerVersionClient(new HttpClient(BreakingOff()), Profiles()).GetServerVersionAsync();

        Assert.Equal(
            (OperateSectionStatus.Unavailable, "The connected server's capability manifest is unreachable or returned an unreadable response."),
            (result.Status, result.Message));
    }

    [Fact]
    public async Task ProposalWhoseAnswerBreaksOff_IsAFailedRead()
    {
        var proposals = new HttpConsoleProposalsClient(new HttpClient(BreakingOff()), Profiles(), new InMemoryConsoleAccountSessionStore());

        var result = await proposals.GetAsync("proposal-1");

        Assert.Equal(
            (OperateSectionStatus.Unavailable, "The honua-server proposals API is unreachable or returned an unreadable response."),
            (result.Status, result.Message));
    }

    private static ScriptedHttpHandler BreakingOff() => new(_ => Task.FromResult(
        new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new BrokenStream()) }));

    private static HttpConsoleGitOpsReleaseClient Client(ScriptedHttpHandler handler, TimeSpan? limit = null) =>
        new(new HttpClient(handler) { Timeout = limit ?? Wait }, Profiles());

    private static InMemoryConsoleEnvironmentProfileStore Profiles()
    {
        var profile = new ConsoleEnvironmentProfile
        {
            Id = "live",
            DisplayName = "Live",
            ServerBaseUri = new Uri("https://server.example"),
            UpdatedAt = DateTimeOffset.UnixEpoch,
        };
        return new([profile], activeProfileId: profile.Id);
    }

    private sealed class StalledStream : MemoryStream
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return 0;
        }
    }
}
