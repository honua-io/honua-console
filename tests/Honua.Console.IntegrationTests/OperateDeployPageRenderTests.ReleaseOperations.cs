using Bunit;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;

namespace Honua.Console.IntegrationTests;

public sealed partial class OperateDeployPageRenderTests
{
    private const string FirstPageOnly =
        "Only the first 50 releases were read. The server may have more. Operations of other releases are not shown here.";

    [Theory]
    [InlineData("Submitted")]
    [InlineData("Reconciling")]
    [InlineData("RollbackRequested")]
    [InlineData("ManualInterventionRequired")]
    public void OpenOperationOfARelease_IsListed(string status)
    {
        using var ctx = NewContext(
            new InMemoryConsoleDeployApprovalClient([OperationOfRelease(status)]), releaseClient: ReleaseWith(status));

        var page = ctx.Render<OperateDeployPage>();

        page.WaitForAssertion(() =>
        {
            Assert.Equal("op-9", page.Find("#cross-env-promote .operate-deploy-proposal-id").TextContent.Trim());
            Assert.Equal("op-9", page.Find("#deploy-approvals .operate-deploy-proposal-id").TextContent.Trim());
        }, TimeSpan.FromSeconds(5));
        Assert.DoesNotContain("None of ", page.Markup, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Submitted", "Rollback\u2026")]
    [InlineData("AwaitingApproval", "")]
    [InlineData("RollbackRequested", "")]
    public void ListedOperationOfARelease_OffersOnlyWhatTheServerAllows(string status, string expected)
    {
        using var ctx = NewContext(
            new InMemoryConsoleDeployApprovalClient([OperationOfRelease(status)]), releaseClient: ReleaseWith(status));
        var page = ctx.Render<OperateDeployPage>();
        page.WaitForAssertion(() => Assert.NotNull(page.Find("#cross-env-promote .operate-deploy-proposal-select")), TimeSpan.FromSeconds(5));

        page.Find("#cross-env-promote .operate-deploy-proposal-select").Click();

        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-promotion-outcome] .operate-deploy-action-row")), TimeSpan.FromSeconds(5));
        var offered = page.FindAll("[data-promotion-outcome] .operate-deploy-action-row button").Select(button => button.TextContent.Trim());
        Assert.Equal(expected, string.Join(", ", offered));
    }

    [Fact]
    public void FinishedOperationOfARelease_IsNotReadAgain()
    {
        var approvals = new RecoveringApprovalClient(OperationOfRelease("Succeeded"));
        using var ctx = NewContext(approvals, releaseClient: ReleaseWith("Succeeded"));

        var page = ctx.Render<OperateDeployPage>();

        page.WaitForAssertion(() => Assert.Contains(
            "No tracked operations open", page.Find("#deploy-approvals").TextContent, StringComparison.Ordinal), TimeSpan.FromSeconds(5));
        Assert.Empty(approvals.LookedUp);
    }

    [Fact]
    public void FullPageOfReleases_IsNotShownAsAllOfThem()
    {
        using var ctx = NewContext(new InMemoryConsoleDeployApprovalClient(), releaseClient: ReleaseServer.Client(releases: 50));

        var page = ctx.Render<OperateDeployPage>();

        page.WaitForAssertion(() =>
        {
            Assert.Contains(FirstPageOnly, page.Find("#cross-env-promote").TextContent, StringComparison.Ordinal);
            Assert.Contains(FirstPageOnly, page.Find("#deploy-approvals").TextContent, StringComparison.Ordinal);
        }, TimeSpan.FromSeconds(5));
        Assert.DoesNotContain("None of ", page.Markup, StringComparison.Ordinal);
        Assert.Equal(
            "Only the first 50 releases were read. The server may have more.",
            page.Find("#cross-env-promote [data-releases-partial]").TextContent.Trim());
    }

    [Fact]
    public async Task UpgradeThatHasFinished_StaysInItsCardWithTheTypedReason()
    {
        const string card = "[data-upgrade-outcome]";
        var approvals = new InMemoryConsoleDeployApprovalClient([SubmittedUpgrade("upgrade-op"), AwaitingPromotion("promo-op")]);
        using var ctx = NewContext(approvals);
        var page = RenderLinked(ctx, "upgrade-op");
        page.WaitForAssertion(() => Assert.NotNull(page.Find($"{card} textarea")), TimeSpan.FromSeconds(5));
        page.Find($"{card} textarea").Change("typed for the upgrade");
        await TrackAsync(page, "promo-op");
        await approvals.PromoteAsync("upgrade-op", null);

        await TrackAsync(page, "promo-op");

        Assert.Equal("upgrade-op", page.Find($"{card} h3").TextContent.Trim());
        Assert.Equal("typed for the upgrade", page.Find($"{card} textarea").GetAttribute("value"));
    }

    [Fact]
    public async Task NewerUpgrade_ReplacesTheOneThatHasFinished()
    {
        var newer = SubmittedUpgrade("newer-op") with { CreatedAt = DateTimeOffset.UtcNow.AddHours(1) };
        var release = OperateReleasesPageRenderTests.BuildDetail(blocked: false);
        var operation = release.Operation! with { Status = "Succeeded", DeployOperationId = "newer-op" };
        var releases = new StubReleaseClient([]) { Detail = release with { Operation = operation } };
        var approvals = new InMemoryConsoleDeployApprovalClient([SubmittedUpgrade("upgrade-op"), newer, AwaitingPromotion("promo-op")]);
        using var ctx = NewContext(approvals, releaseClient: releases);
        var page = RenderLinked(ctx, "upgrade-op");
        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-upgrade-outcome] h3")), TimeSpan.FromSeconds(5));
        await TrackAsync(page, "promo-op");
        Assert.Equal("upgrade-op", page.Find("[data-upgrade-outcome] h3").TextContent.Trim());

        releases.Proposals = [release.Proposal];
        await approvals.PromoteAsync("upgrade-op", null);
        await TrackAsync(page, "promo-op");

        Assert.Equal("newer-op", page.Find("[data-upgrade-outcome] h3").TextContent.Trim());
    }

    private static async Task TrackAsync(IRenderedComponent<OperateDeployPage> page, string operationId)
    {
        page.Find("[data-track-operation-id]").Change(operationId);
        await page.Find("[data-track-operation]").ClickAsync(new());
    }

    internal static DeployOperationProposal OperationOfRelease(string status) => AwaitingPromotion("op-9") with
    {
        Lifecycle = DeployOperationPresentation.MapLifecycle(status),
        RawStatus = status,
    };

    private static StubReleaseClient ReleaseWith(string status)
    {
        var release = OperateReleasesPageRenderTests.BuildDetail(blocked: false);
        return new([release.Proposal]) { Detail = release with { Operation = release.Operation! with { Status = status } } };
    }
}
