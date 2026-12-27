using Bunit;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed class OperatePlatformReleaseConvergeCardTests
{
    [Fact]
    public void NoDeclaredRelease_RendersHonestEmptyState()
    {
        var client = new InMemoryConsoleDeployOperationsClient();

        using var ctx = new BunitContext();
        ctx.Services.AddSingleton<IConsoleDeployOperationsClient>(client);

        var card = ctx.Render<OperatePlatformReleaseConvergeCard>();

        card.WaitForAssertion(
            () => Assert.Contains("No platform release declared", card.Markup, StringComparison.Ordinal),
            TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void DeclaredButSkewedRelease_ShowsSkewedBadge_AndConvergeUnavailableByDefault()
    {
        var client = new InMemoryConsoleDeployOperationsClient(preflight: SkewedRelease());

        using var ctx = new BunitContext();
        ctx.Services.AddSingleton<IConsoleDeployOperationsClient>(client);

        var card = ctx.Render<OperatePlatformReleaseConvergeCard>();

        card.WaitForAssertion(
            () =>
            {
                Assert.Equal("Version mismatch", card.Find("[data-coversion-badge]").TextContent.Trim());
                Assert.Contains("worker-2", card.Markup, StringComparison.Ordinal);
            },
            TimeSpan.FromSeconds(5));

        card.Find("[data-converge]").Click();

        card.WaitForAssertion(
            () => Assert.Contains("not available on the connected server", card.Markup, StringComparison.OrdinalIgnoreCase),
            TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void SeededConvergeSuccess_ShowsProposalChip_NeverDirectExecute()
    {
        var converge = OperateSectionResult<PlatformReleaseConvergeView>.Allowed(new PlatformReleaseConvergeView(
        [
            new("worker-2", new OperateStatus("awaiting approval", "A proposal was created."))
            {
                ProposalId = "prop-converge-1",
                OperationId = "op-converge-1",
                LastAppliedRevision = "rev-7",
            },
        ]));
        var client = new InMemoryConsoleDeployOperationsClient(preflight: SkewedRelease(), converge: converge);

        using var ctx = new BunitContext();
        ctx.Services.AddSingleton<IConsoleDeployOperationsClient>(client);

        var card = ctx.Render<OperatePlatformReleaseConvergeCard>();

        card.WaitForAssertion(() => Assert.NotNull(card.Find("[data-converge]")), TimeSpan.FromSeconds(5));
        card.Find("[data-converge]").Click();

        card.WaitForAssertion(
            () =>
            {
                var target = card.Find("[data-converge-target='worker-2']");
                Assert.Equal("rev-7", target.Children[2].TextContent.Trim());
                Assert.Contains("A proposal was created.", target.TextContent, StringComparison.Ordinal);
                Assert.Equal(["prop-converge-1", "op-converge-1"],
                    target.QuerySelectorAll("[data-correlation-id]").Select(chip => chip.GetAttribute("data-correlation-id")));
            },
            TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void ConvergeAnswerWithoutTargets_SaysOnlyThatNoneWasReported()
    {
        using var ctx = new BunitContext();
        ctx.Services.AddSingleton<IConsoleDeployOperationsClient>(new InMemoryConsoleDeployOperationsClient(
            preflight: SkewedRelease(),
            converge: OperateSectionResult<PlatformReleaseConvergeView>.Allowed(new PlatformReleaseConvergeView([]))));
        var card = ctx.Render<OperatePlatformReleaseConvergeCard>();

        card.Find("[data-converge]").Click();

        Assert.Equal("The server reported no target.", card.Find("[data-converge-no-targets]").TextContent.Trim());
    }

    [Theory]
    [InlineData("""{"targets":[{"targetId":"worker-2","outcome":"proposal_created","proposalId":"prop-1"}]}""", "prop-1")]
    [InlineData(null, "it is not known whether the request was carried out")]
    public async Task ConvergeAnswer_StaysWhenThePreflightCannotBeReadAgain(string? answer, string expected)
    {
        using var ctx = new BunitContext();
        var server = new ConvergeServer(answer);
        var card = await RenderAsync(ctx, server);
        server.IsPreflightReadable = false;

        await card.Find("[data-converge]").ClickAsync(new());

        Assert.Contains(expected, card.Markup, StringComparison.Ordinal);
        Assert.Equal(LastReadNotice.Text, card.Find("[data-not-read-again]").TextContent.Trim());
        Assert.False(card.Find("[data-converge]").HasAttribute("disabled"));
        Assert.DoesNotContain("unreachable", card.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ConvergeAnswer_IsShownWhileThePreflightIsStillRead()
    {
        using var ctx = new BunitContext();
        var server = new ConvergeServer("""{"targets":[]}""");
        var card = await RenderAsync(ctx, server);
        server.HeldPreflight = new TaskCompletionSource();

        var converging = card.Find("[data-converge]").ClickAsync(new());

        card.WaitForAssertion(() => Assert.NotNull(card.Find("[data-converge-no-targets]")), TimeSpan.FromSeconds(5));
        server.HeldPreflight.SetResult();
        await converging;
    }

    private static async Task<IRenderedComponent<OperatePlatformReleaseConvergeCard>> RenderAsync(BunitContext ctx, ConvergeServer server)
    {
        ctx.Services.AddSingleton(server.Client());
        var card = ctx.Render<OperatePlatformReleaseConvergeCard>();
        await card.WaitForElementAsync("[data-converge]", TimeSpan.FromSeconds(5));
        return card;
    }

    private static OperateSectionResult<DeployPreflightView> SkewedRelease() =>
        OperateSectionResult<DeployPreflightView>.Allowed(new DeployPreflightView(
            Status: new OperateStatus("warning", "not ready"),
            ReadyForCoordinatedDeploy: false,
            Message: "not ready",
            DiagnosticsIncluded: true,
            UpgradeRequired: false,
            PlanAvailable: true,
            PendingScripts: [],
            ExecutedButNotDiscoveredScripts: [],
            PlanError: null,
            DatabaseCompatible: true,
            DatabaseWarnings: [],
            DatabaseErrorMessage: null,
            PlatformReleaseDeclared: true,
            PlatformReleaseCoVersioned: false,
            SkewedPlaneIds: ["worker-2"]));
}
