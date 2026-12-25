using Bunit;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed partial class OperateServerUpgradeCardTests
{
    private const string AnotherOperation = "another-op";

    [Fact]
    public async Task FirstReadingThatEndsAfterTheUpgrade_IsStillComparedWith()
    {
        var health = new HeldHealthDataSource();
        using var ctx = NewHealthContext(health);
        var card = RenderVerifyCard(ctx);
        await ReportAsync(card, DeployOperationLifecycle.Succeeded);

        await card.InvokeAsync(() => health.Readings[1].SetResult(Healthy("after")));
        Assert.Empty(card.FindAll("[data-upgrade-verify-summary]"));
        await card.InvokeAsync(() => health.Readings[0].SetResult(WithOverall("critical")));

        card.WaitForAssertion(
            () => Assert.Contains("critical healthy healthy", NormalizedText(card.Find("[data-verify-row='Overall status']")), StringComparison.Ordinal),
            TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task HealthIsReadAtTheEnd_WhileTheServerVersionIsStillBeingRead()
    {
        var health = new HeldHealthDataSource();
        using var ctx = NewHealthContext(health, new SequencedVersionClient(new TaskCompletionSource<OperateSectionResult<ServerVersionInfo>>().Task));
        var card = RenderVerifyCard(ctx);
        await ReportAsync(card, DeployOperationLifecycle.Reconciling);
        Assert.Single(health.Readings);

        await ReportAsync(card, DeployOperationLifecycle.Succeeded).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(2, health.Readings.Count);
    }

    [Fact]
    public async Task AnotherOperation_ClearsTheComparison()
    {
        using var ctx = NewVerifyContext(Operation(DeployOperationLifecycle.Reconciling), Healthy("before"), Healthy("after"));
        var card = RenderVerifyCard(ctx);
        await ReportAsync(card, DeployOperationLifecycle.Succeeded);
        Assert.Contains("upgrade-verify-op", card.Find("[data-upgrade-verify-summary] h4").TextContent, StringComparison.Ordinal);

        card.Render(p => p.Add(x => x.UpgradeOperationId, AnotherOperation));

        Assert.Empty(card.FindAll("[data-upgrade-verify-summary]"));
    }

    [Fact]
    public async Task ReadingOfAnEarlierOperation_IsNotShownForAnotherOne()
    {
        var health = new HeldHealthDataSource();
        using var ctx = NewHealthContext(health);
        var card = RenderVerifyCard(ctx);
        await ReportAsync(card, DeployOperationLifecycle.Succeeded);
        card.Render(p => p.Add(x => x.UpgradeOperationId, AnotherOperation));

        await card.InvokeAsync(() => health.Readings.ToList().ForEach(reading => reading.SetResult(Healthy("late"))));

        Assert.Empty(card.FindAll("[data-upgrade-verify-summary]"));
    }

    [Fact]
    public void NothingIsSaidAboutAnOperationThatIsNoLongerOpen()
    {
        using var ctx = NewVerifyContext(Operation(DeployOperationLifecycle.Succeeded), Healthy("after"));
        var card = RenderVerifyCard(ctx);
        card.WaitForAssertion(() => Assert.Single(card.FindAll("[data-upgrade-not-compared]")), TimeSpan.FromSeconds(5));

        card.Render(p => p.Add(x => x.UpgradeOperationId, null));

        Assert.Empty(card.FindAll("[data-upgrade-not-compared]"));
    }

    [Fact]
    public async Task UpgradeThatNeedsManualWork_HasTheVersionReadAgain()
    {
        using var ctx = NewContext(
            new SequencedVersionClient(Task.FromResult(VersionRead("1.4.2")), Task.FromResult(VersionRead("1.5.0"))),
            new ScriptedApprovalClient(Operation(DeployOperationLifecycle.Reconciling)));
        var card = RenderVerifyCard(ctx);

        await ReportAsync(card, DeployOperationLifecycle.ManualInterventionRequired);

        Assert.Equal("1.5.0", card.Find("[data-detected-version]").TextContent);
    }

    [Theory]
    [InlineData(OperateSectionStatus.Unavailable, OperateSectionStatus.Unavailable, "Neither health reading could be read, so nothing is compared.")]
    [InlineData(OperateSectionStatus.Unavailable, OperateSectionStatus.Allowed, "The health reading from when the operation was opened could not be read, so there is nothing to compare with.")]
    [InlineData(OperateSectionStatus.Allowed, OperateSectionStatus.Unavailable, "The health reading after the operation could not be read, so its effect is not known.")]
    public void Comparison_SaysWhichReadingIsMissing(OperateSectionStatus before, OperateSectionStatus after, string expected)
    {
        using var ctx = new BunitContext();

        var summary = ctx.Render<OperateUpgradeVerifySummary>(p => p
            .Add(x => x.OperationId, "upgrade-verify-op")
            .Add(x => x.Summary, OperateUpgradeVerifySummaryData.Build(Reading(before), Reading(after))));

        Assert.Contains(expected, summary.Markup, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"migration":{},"diagnosticsIncluded":true}""", "not reported")]
    [InlineData("""{"migration":{},"databaseCompatibility":{"isCompatible":true},"diagnosticsIncluded":true}""", "yes")]
    public void Preflight_SaysWhetherTheDatabaseIsCompatible(string json, string expected)
    {
        var response = System.Text.Json.JsonSerializer.Deserialize<Honua.Console.Contracts.DeployPreflightResponse>(json)!;
        using var ctx = new BunitContext();

        var panel = ctx.Render<OperateDeployPreflightPanel>(p => p.Add(
            x => x.Result, OperateSectionResult<DeployPreflightView>.Allowed(DeployPreflightMapper.Map(response))));

        var term = Assert.Single(panel.FindAll("dt"), term => term.TextContent == "Database compatible");
        Assert.Equal(expected, term.NextElementSibling!.TextContent);
    }

    private static OperateSectionResult<OpsHealthView> Reading(OperateSectionStatus status) =>
        status == OperateSectionStatus.Allowed ? Healthy("read") : OperateSectionResult<OpsHealthView>.Denied(status, "not reachable");

    private static BunitContext NewHealthContext(IOpsHealthDataSource health, IConsoleServerVersionClient? versions = null) => NewContext(
        versions ?? new InMemoryConsoleServerVersionClient(Version("1.4.2")),
        new ScriptedApprovalClient(Operation(DeployOperationLifecycle.Reconciling)),
        healthDataSource: health);

    private sealed class HeldHealthDataSource : IOpsHealthDataSource
    {
        public List<TaskCompletionSource<OperateSectionResult<OpsHealthView>>> Readings { get; } = [];

        public Task<OperateSectionResult<OpsHealthView>> GetSnapshotAsync(CancellationToken cancellationToken = default)
        {
            Readings.Add(new());
            return Readings[^1].Task;
        }

        public Task<OperateSectionResult<OpsHealthTrendView>> GetHistoryAsync(
            OpsHealthTrendRangeSelection selection, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
