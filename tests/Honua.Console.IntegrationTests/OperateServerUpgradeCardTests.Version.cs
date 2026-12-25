using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.IntegrationTests;

public sealed partial class OperateServerUpgradeCardTests
{
    [Theory]
    [InlineData(OperateSectionStatus.Allowed, "1.5.0", 0)]
    [InlineData(OperateSectionStatus.Unavailable, "1.4.2", 1)]
    public async Task CurrentVersion_IsReadAgainWhenTheUpgradeHasEnded(OperateSectionStatus reread, string expected, int notices)
    {
        var versions = new SequencedVersionClient(
            Task.FromResult(VersionRead("1.4.2")),
            Task.FromResult(reread == OperateSectionStatus.Allowed ? VersionRead("1.5.0") : VersionUnread));
        var approvals = new ScriptedApprovalClient(Operation(DeployOperationLifecycle.Reconciling));
        using var ctx = NewContext(versions, approvals);
        var card = RenderVerifyCard(ctx);
        card.WaitForAssertion(() => Assert.NotNull(card.Find("[data-upgrade-outcome] h3")), TimeSpan.FromSeconds(5));

        await ReportAsync(card, DeployOperationLifecycle.Succeeded);

        Assert.Equal(expected, card.Find("[data-detected-version]").TextContent);
        Assert.Equal(notices, card.FindAll("[data-not-read-again]").Count);
    }

    [Fact]
    public void VersionDetails_NameTheRouteThatTheVersionIsReadFrom()
    {
        using var ctx = NewContext(new InMemoryConsoleServerVersionClient(Version("1.4.2")));
        var card = ctx.Render<OperateServerUpgradeCard>();

        card.WaitForAssertion(
            () => Assert.Equal(
                $"GET /{ServerVersionAdminRoutes.Manifest()}",
                card.Find(".operate-upgrade-details dd").TextContent),
            TimeSpan.FromSeconds(5));
    }

    [Theory]
    [InlineData(OperateSectionStatus.Allowed)]
    [InlineData(OperateSectionStatus.Unavailable)]
    public async Task VersionReadAgainAtTheEnd_IsNotReplacedByTheSlowFirstRead(OperateSectionStatus firstRead)
    {
        var first = new TaskCompletionSource<OperateSectionResult<ServerVersionInfo>>();
        using var ctx = NewContext(
            new SequencedVersionClient(first.Task, Task.FromResult(VersionRead("1.5.0"))),
            new ScriptedApprovalClient(Operation(DeployOperationLifecycle.Reconciling)));
        var card = RenderVerifyCard(ctx);
        card.WaitForAssertion(() => Assert.NotNull(card.Find("[data-upgrade-outcome] h3")), TimeSpan.FromSeconds(5));
        await ReportAsync(card, DeployOperationLifecycle.Succeeded);

        await card.InvokeAsync(() => first.SetResult(firstRead == OperateSectionStatus.Allowed ? VersionRead("1.4.2") : VersionUnread));

        Assert.Equal("1.5.0", card.Find("[data-detected-version]").TextContent);
        Assert.Empty(card.FindAll("[data-not-read-again]"));
    }

    [Theory]
    [InlineData(OperateSectionStatus.Allowed, 0, 0)]
    [InlineData(OperateSectionStatus.Unavailable, 1, 1)]
    public async Task Preflight_IsReadAgainWhenTheUpgradeHasEnded(OperateSectionStatus reread, int blocked, int notices)
    {
        var server = new InMemoryConsoleDeployOperationsClient(preflight: OperateSectionResult<DeployPreflightView>.Allowed(
            DeployPreflightMapper.Map(new() { Status = "blocked", Message = "reported" })));
        using var ctx = NewContext(
            new InMemoryConsoleServerVersionClient(Version("1.4.2")),
            new ScriptedApprovalClient(Operation(DeployOperationLifecycle.Reconciling)),
            server);
        var card = RenderVerifyCard(ctx);
        card.WaitForAssertion(() => Assert.Single(card.FindAll("[data-preflight-blocked]")), TimeSpan.FromSeconds(5));

        server.Preflight = reread == OperateSectionStatus.Allowed
            ? new InMemoryConsoleDeployOperationsClient().Preflight
            : OperateSectionResult<DeployPreflightView>.Denied(reread, "not reachable");
        await ReportAsync(card, DeployOperationLifecycle.Succeeded);

        Assert.Equal(
            (blocked, notices),
            (card.FindAll("[data-preflight-blocked]").Count, card.FindAll("[data-not-read-again]").Count));
    }

    [Fact]
    public async Task ProblemThroughoutTheUpgrade_IsDescribedByItsReadings_AlsoAfterARollback()
    {
        using var ctx = NewVerifyContext(Operation(DeployOperationLifecycle.Reconciling), WithOverall("critical"));
        var card = RenderVerifyCard(ctx);

        await ReportAsync(card, DeployOperationLifecycle.Succeeded);
        await ReportAsync(card, DeployOperationLifecycle.RolledBack);

        Assert.Equal(
            "Overall status critical critical critical There was a problem when the operation was opened, and also after it succeeded.",
            NormalizedText(card.Find("[data-verify-row='Overall status']")));
    }

    [Fact]
    public async Task Comparison_StaysWhenTheFinishedOperationLeavesTheQueue()
    {
        using var ctx = NewVerifyContext(Operation(DeployOperationLifecycle.Reconciling), Healthy("before"), Healthy("after"));
        var card = RenderVerifyCard(ctx);
        await ReportAsync(card, DeployOperationLifecycle.Succeeded);

        card.Render(p => p.Add(x => x.UpgradeOperationId, null));

        Assert.NotEmpty(card.FindAll("[data-upgrade-verify-summary]"));
    }

    private static OperateSectionResult<ServerVersionInfo> VersionUnread { get; } =
        OperateSectionResult<ServerVersionInfo>.Denied(OperateSectionStatus.Unavailable, "not reachable");

    private static OperateSectionResult<ServerVersionInfo> VersionRead(string version) =>
        OperateSectionResult<ServerVersionInfo>.Allowed(Version(version));

    private sealed class SequencedVersionClient(params Task<OperateSectionResult<ServerVersionInfo>>[] results) : IConsoleServerVersionClient
    {
        private int _index;

        public Task<OperateSectionResult<ServerVersionInfo>> GetServerVersionAsync(CancellationToken cancellationToken = default) =>
            results[Math.Min(_index++, results.Length - 1)];
    }
}
