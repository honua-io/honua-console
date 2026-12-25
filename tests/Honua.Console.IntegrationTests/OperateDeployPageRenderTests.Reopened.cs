using Bunit;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed partial class OperateDeployPageRenderTests
{
    [Theory]
    [InlineData("upgrade-op")]
    [InlineData("op-9")]
    public async Task FinishedOperationThatIsOpenAgain_IsListed(string operationId)
    {
        var approvals = new InMemoryConsoleDeployApprovalClient([Finished(SubmittedUpgrade("upgrade-op")), OperationOfRelease("Succeeded")]);
        using var ctx = NewContext(approvals);
        var page = RenderLinked(ctx, operationId);
        page.WaitForAssertion(() => Assert.NotNull(Panel(page, operationId)), TimeSpan.FromSeconds(5));
        Assert.Empty(page.FindAll("#deploy-approvals .operate-deploy-proposal-id"));

        var changed = await approvals.RollbackAsync(operationId, "by a second operator");
        await page.InvokeAsync(() => Panel(page, operationId)!.OnStatusChanged.InvokeAsync(changed.Value));

        Assert.Equal(operationId, page.Find("#deploy-approvals .operate-deploy-proposal-id").TextContent.Trim());
    }

    [Fact]
    public async Task OperationThatTheListDoesNotReturn_IsLookedUpOnce()
    {
        var approvals = new RecoveringApprovalClient(OperationOfRelease("Succeeded")) { IsReachable = true };
        using var ctx = NewContext(approvals);
        var page = RenderLinked(ctx, "op-9");
        page.WaitForAssertion(() => Assert.NotNull(Panel(page, "op-9")), TimeSpan.FromSeconds(5));
        var before = approvals.LookedUp.Count;

        await page.InvokeAsync(() => Panel(page, "op-9")!.OnStatusChanged.InvokeAsync(OperationOfRelease("RollbackRequested")));
        await page.InvokeAsync(() => Panel(page, "op-9")!.OnStatusChanged.InvokeAsync(OperationOfRelease("RollbackRequested")));

        Assert.Equal(before + 1, approvals.LookedUp.Count);
    }

    [Fact]
    public async Task ReleasesThatAreStillBeingRead_AreNotShownAsNone()
    {
        var held = new TaskCompletionSource<OperateSectionResult<IReadOnlyList<GitOpsReleaseProposal>>>();
        var releases = new StubReleaseClient([]);
        releases.HeldProposals.Enqueue(held);
        using var ctx = NewContext(new InMemoryConsoleDeployApprovalClient([]), releaseClient: releases);
        var capabilities = new LateCapabilityManifest { FirstRefresh = new() };
        ctx.Services.AddSingleton<IConsoleCapabilityManifest>(capabilities);
        var page = ctx.Render<OperateDeployPage>();
        await page.InvokeAsync(capabilities.FirstRefresh.SetResult);

        await page.InvokeAsync(capabilities.Complete);

        Assert.NotNull(page.Find("#cross-env-promote"));
        Assert.DoesNotContain("No promotions available", page.Markup, StringComparison.Ordinal);
        await page.InvokeAsync(() => held.SetResult(OperateSectionResult<IReadOnlyList<GitOpsReleaseProposal>>.Allowed([])));
        Assert.Contains("No promotions available", page.Markup, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(OperateSectionStatus.Allowed)]
    [InlineData(OperateSectionStatus.Unavailable)]
    public async Task Releases_AreNotReplacedByAnOlderReadThatEndsLater(OperateSectionStatus older)
    {
        var held = new TaskCompletionSource<OperateSectionResult<IReadOnlyList<GitOpsReleaseProposal>>>();
        var releases = new StubReleaseClient([Promotion() with { Title = "First read" }]);
        using var ctx = NewContext(new InMemoryConsoleDeployApprovalClient([AwaitingPromotion("promo-op")]), releaseClient: releases);
        var page = RenderLinked(ctx, "promo-op");
        page.WaitForAssertion(() => Assert.Contains("First read", page.Markup, StringComparison.Ordinal), TimeSpan.FromSeconds(5));
        releases.HeldProposals.Enqueue(held);
        var olderRead = TrackAsync(page, "promo-op");
        releases.Proposals = [Promotion() with { Title = "Newer read" }];
        await TrackAsync(page, "promo-op");

        await page.InvokeAsync(() => held.SetResult(older == OperateSectionStatus.Allowed
            ? OperateSectionResult<IReadOnlyList<GitOpsReleaseProposal>>.Allowed([Promotion() with { Title = "Older read" }])
            : OperateSectionResult<IReadOnlyList<GitOpsReleaseProposal>>.Denied(older, "not reachable")));
        await olderRead;

        Assert.Contains("Newer read", page.Find("[data-promote-available]").TextContent, StringComparison.Ordinal);
        Assert.Empty(page.FindAll("#cross-env-promote > [data-not-read-again]"));
    }

    [Fact]
    public async Task UnfinishedUpgrade_IsNotReplacedByANewerOne()
    {
        var awaiting = AwaitingUpgrade("upgrade-op");
        var newer = SubmittedUpgrade("newer-op") with { CreatedAt = DateTimeOffset.UtcNow.AddHours(1) };
        var release = OperateReleasesPageRenderTests.BuildDetail(blocked: false);
        using var ctx = NewContext(
            new InMemoryConsoleDeployApprovalClient([awaiting, newer, AwaitingPromotion("promo-op")]),
            releaseClient: new StubReleaseClient([release.Proposal])
            {
                Detail = release with { Operation = release.Operation! with { DeployOperationId = "newer-op" } },
            });
        var page = RenderLinked(ctx, "upgrade-op");
        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-upgrade-outcome] h3")), TimeSpan.FromSeconds(5));

        await TrackAsync(page, "promo-op");

        Assert.Contains("newer-op", page.Find("#deploy-approvals").TextContent, StringComparison.Ordinal);
        Assert.Equal("upgrade-op", page.Find("[data-upgrade-outcome] h3").TextContent.Trim());
    }

    [Fact]
    public async Task AnswerThatEndsAnUpgrade_StaysOnTheCard()
    {
        var approvals = ApprovalsWithNewerUpgrade(OperateSectionResult<DeployOperationProposal>.Allowed(
            AwaitingUpgrade("upgrade-op") with { Lifecycle = DeployOperationLifecycle.Failed, RawStatus = "Failed" }));
        using var ctx = NewContext(approvals, releaseClient: ReleaseOfNewerUpgrade());
        var page = await RenderBesidePromotionAsync(ctx);

        await ApproveUpgradeAsync(page);

        Assert.Equal("upgrade-op", page.Find("[data-upgrade-outcome] h3").TextContent.Trim());
        Assert.NotEmpty(page.Find("[data-upgrade-outcome] .operate-deploy-action-message").TextContent.Trim());
    }

    [Theory]
    [InlineData("The deployment changed.")]
    [InlineData("The server gave no usable answer, so it is not known whether the request was carried out.")]
    public async Task RequestThatWasNotAccepted_StaysOnTheCardWhenTheUpgradeFinishes(string answer)
    {
        var approvals = ApprovalsWithNewerUpgrade(OperateSectionResult<DeployOperationProposal>.Denied(OperateSectionStatus.Unavailable, answer));
        using var ctx = NewContext(approvals, releaseClient: ReleaseOfNewerUpgrade());
        var page = await RenderBesidePromotionAsync(ctx);
        await ApproveUpgradeAsync(page);

        approvals.Change(Finished(AwaitingUpgrade("upgrade-op")));
        await TrackAsync(page, "promo-op");

        Assert.Equal("upgrade-op", page.Find("[data-upgrade-outcome] h3").TextContent.Trim());
        Assert.Contains(answer, page.Find("[data-upgrade-outcome] .operate-deploy-action-message").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OpenedUpgradeThatIsRolledBack_StaysWhenAPromotionIsOpened()
    {
        var approvals = ApprovalsWithNewerUpgrade(null);
        approvals.Change(Finished(SubmittedUpgrade("upgrade-op")));
        using var ctx = NewContext(approvals, releaseClient: ReleaseOfNewerUpgrade());
        var page = RenderLinked(ctx, "upgrade-op");
        page.WaitForAssertion(() => Assert.Contains("newer-op", ListedIds(page)), TimeSpan.FromSeconds(5));

        await approvals.RollbackAsync("upgrade-op", "by a second operator");
        await TrackAsync(page, "promo-op");

        Assert.Equal("upgrade-op", page.Find("[data-upgrade-outcome] h3").TextContent.Trim());
    }

    [Fact]
    public async Task OperationThatIsOpenAgainAfterItWasListed_IsListedAgain()
    {
        var approvals = new RecoveringApprovalClient(OperationOfRelease("Submitted"), AwaitingPromotion("promo-op")) { IsReachable = true };
        using var ctx = NewContext(approvals);
        var page = RenderLinked(ctx, "promo-op");
        page.WaitForAssertion(() => Assert.Equal(["promo-op"], ListedIds(page)), TimeSpan.FromSeconds(5));
        Open(ctx, "op-9");
        page.WaitForAssertion(() => Assert.Contains("op-9", ListedIds(page)), TimeSpan.FromSeconds(5));
        Open(ctx, "promo-op");
        approvals.Change(OperationOfRelease("Succeeded"));
        await TrackAsync(page, "promo-op");
        Assert.Equal(["promo-op"], ListedIds(page));

        approvals.Change(OperationOfRelease("RollbackRequested"));
        Open(ctx, "op-9");

        page.WaitForAssertion(() => Assert.Contains("op-9", ListedIds(page)), TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task EveryOpenPanel_HasItsOwnReasonFieldAndHeading()
    {
        using var ctx = NewContext(new InMemoryConsoleDeployApprovalClient([SubmittedUpgrade("upgrade-op"), AwaitingPromotion("promo-op")]));
        var page = RenderLinked(ctx, "upgrade-op");
        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-upgrade-outcome] textarea")), TimeSpan.FromSeconds(5));
        await TrackAsync(page, "promo-op");

        foreach (var panel in new[] { "[data-upgrade-outcome]", "[data-promotion-outcome]" })
        {
            var field = page.Find($"{panel} textarea").Id;
            Assert.Equal(field, page.Find($"{panel} .operate-deploy-reason-label").GetAttribute("for"));
            Assert.Single(page.FindAll($"[id='{field}']"));
            var heading = page.Find($"{panel} .operate-deploy-approval-panel h3").Id;
            Assert.Equal(heading, page.Find($"{panel} .operate-deploy-approval-panel").GetAttribute("aria-labelledby"));
            Assert.Single(page.FindAll($"[id='{heading}']"));
        }
    }

    [Fact]
    public void OpeningAnUpgrade_KeepsTheOpenPromotionAndItsTypedReason()
    {
        const string reason = "[data-promotion-outcome] textarea";
        using var ctx = NewContext(new InMemoryConsoleDeployApprovalClient([SubmittedUpgrade("upgrade-op"), AwaitingPromotion("promo-op")]));
        var page = RenderLinked(ctx, "promo-op");
        page.WaitForAssertion(() => Assert.NotNull(page.Find(reason)), TimeSpan.FromSeconds(5));
        page.Find(reason).Change("typed for the promotion");

        ctx.Services.GetRequiredService<NavigationManager>().NavigateTo("/operate/deploy?operationId=upgrade-op");

        page.WaitForAssertion(() => Assert.Equal("upgrade-op", page.Find("[data-upgrade-outcome] h3").TextContent.Trim()), TimeSpan.FromSeconds(5));
        Assert.Equal("typed for the promotion", page.Find(reason).GetAttribute("value"));
    }

    [Fact]
    public async Task IdThatWasTypedWhileAnotherOneWasRead_IsKept()
    {
        var approvals = new RecoveringApprovalClient(AwaitingPromotion("promo-op")) { IsReachable = true };
        using var ctx = NewContext(approvals);
        var page = ctx.Render<OperateDeployPage>();
        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-track-operation-id]")), TimeSpan.FromSeconds(5));
        approvals.Held = new();
        var tracked = TrackAsync(page, "promo-op");
        page.Find("[data-track-operation-id]").Change("typed next");

        await page.InvokeAsync(approvals.Held.SetResult);
        await tracked;

        Assert.Equal("typed next", page.Find("[data-track-operation-id]").GetAttribute("value"));
    }

    private static RecoveringApprovalClient ApprovalsWithNewerUpgrade(OperateSectionResult<DeployOperationProposal>? submitAnswer) =>
        new(AwaitingUpgrade("upgrade-op"), SubmittedUpgrade("newer-op") with { CreatedAt = DateTimeOffset.UtcNow.AddHours(1) }, AwaitingPromotion("promo-op"))
        {
            IsReachable = true,
            SubmitAnswer = submitAnswer,
        };

    private static StubReleaseClient ReleaseOfNewerUpgrade()
    {
        var release = OperateReleasesPageRenderTests.BuildDetail(blocked: false);
        return new([release.Proposal])
        {
            Detail = release with { Operation = release.Operation! with { DeployOperationId = "newer-op" } },
        };
    }

    private static async Task<IRenderedComponent<OperateDeployPage>> RenderBesidePromotionAsync(BunitContext ctx)
    {
        var page = RenderLinked(ctx, "upgrade-op");
        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-upgrade-outcome] textarea")), TimeSpan.FromSeconds(5));
        await TrackAsync(page, "promo-op");
        return page;
    }

    private static async Task ApproveUpgradeAsync(IRenderedComponent<OperateDeployPage> page)
    {
        await page.Find("[data-upgrade-outcome] .operate-deploy-action-row button").ClickAsync(new());
        await page.Find("[data-upgrade-outcome] .operate-deploy-action-row button").ClickAsync(new());
    }

    private static DeployOperationProposal AwaitingUpgrade(string operationId) =>
        SubmittedUpgrade(operationId) with { Lifecycle = DeployOperationLifecycle.AwaitingApproval, RawStatus = "AwaitingApproval" };

    private static IEnumerable<string> ListedIds(IRenderedComponent<OperateDeployPage> page) =>
        page.FindAll("#deploy-approvals .operate-deploy-proposal-id").Select(id => id.TextContent.Trim());

    private static void Open(BunitContext ctx, string operationId) =>
        ctx.Services.GetRequiredService<NavigationManager>().NavigateTo($"/operate/deploy?operationId={operationId}");

    private static DeployOperationProposal Finished(DeployOperationProposal operation) =>
        operation with { Lifecycle = DeployOperationLifecycle.Succeeded, RawStatus = "Succeeded" };

    private static OperateDeploymentApprovalPanel? Panel(IRenderedComponent<OperateDeployPage> page, string operationId) =>
        page.FindComponents<OperateDeploymentApprovalPanel>().SingleOrDefault(panel => panel.Instance.OperationId == operationId)?.Instance;
}
