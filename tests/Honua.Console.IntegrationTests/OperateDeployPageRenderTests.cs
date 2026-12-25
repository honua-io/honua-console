using Bunit;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed partial class OperateDeployPageRenderTests
{
    private static BunitContext NewContext(
        IConsoleDeployApprovalClient approvalClient,
        IConsoleServerVersionClient? versionClient = null,
        IConsoleGitOpsReleaseClient? releaseClient = null,
        IConsoleDeployOperationsClient? deployOperationsClient = null,
        ConsolePresentationMode presentation = ConsolePresentationMode.Legacy)
    {
        var ctx = new BunitContext();
        ctx.JSInterop.SetupModule(Honua.Console.Shell.Components.ConsoleOverlayFocusTrap.ModulePath).Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = presentation == ConsolePresentationMode.V4 });
        ctx.Services.AddSingleton(approvalClient);
        ctx.Services.AddSingleton(versionClient
            ?? new InMemoryConsoleServerVersionClient(
                OperateSectionStatus.Unavailable,
                "No active environment profile is selected."));
        ctx.Services.AddSingleton(releaseClient ?? new EmptyReleaseClient());
        ctx.Services.AddSingleton(ConsoleCapabilityTestManifest.All);
        ctx.Services.AddSingleton(deployOperationsClient ?? new InMemoryConsoleDeployOperationsClient());
        return ctx;
    }

    [Fact]
    public void PresentationKeepsEveryDeploySection()
    {
        using var ctx = NewContext(new InMemoryConsoleDeployApprovalClient(), presentation: ConsolePresentationMode.V4);

        var page = ctx.Render<OperateDeployPage>();

        page.WaitForAssertion(() => Assert.NotNull(page.Find("#deploy-approvals")), TimeSpan.FromSeconds(5));
        Assert.Equal("Deploy", Assert.Single(page.FindAll("h1")).TextContent);
        Assert.Single(page.FindAll(".console-page-heading-v4"));
        Assert.Single(page.FindAll(".console-monitoring-v4.console-deploy-v4"));
        Assert.Contains("operate-monitoring-v4.css", page.Markup, StringComparison.Ordinal);
        foreach (var section in new[] { "#all-operations", "#server-upgrade", "#cross-env-promote", "#platform-release", "#deploy-approvals" })
        {
            Assert.NotNull(page.Find(section));
        }

        Assert.Equal(5, page.FindAll(".operate-section-nav a").Count);
        Assert.Equal("/operate/releases", page.Find("[data-open-releases]").GetAttribute("href"));
        CatalogAdminPreview.CaptureV4("deploy-overview", page.Markup);
    }

    [Fact]
    public void RendersBothCapabilitySections()
    {
        using var ctx = NewContext(new InMemoryConsoleDeployApprovalClient());

        var page = ctx.Render<OperateDeployPage>();

        page.WaitForAssertion(
            () =>
            {
                Assert.NotNull(page.Find("#server-upgrade"));
                Assert.NotNull(page.Find("#cross-env-promote"));
                Assert.NotNull(page.Find("#deploy-approvals"));
                // The cross-env section links to the full release surface.
                Assert.Equal("/operate/releases", page.Find("[data-open-releases]").GetAttribute("href"));
            },
            TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void NoReleaseProposals_RendersHonestEmptyPromoteState()
    {
        using var ctx = NewContext(new InMemoryConsoleDeployApprovalClient());

        var page = ctx.Render<OperateDeployPage>();

        page.WaitForAssertion(
            () =>
            {
                // The "available to promote" surface renders the honest empty state, not a
                // fabricated list, when the server reports no release proposals.
                Assert.Empty(page.FindAll("[data-promote-proposal]"));
                Assert.Contains("No promotions available", page.Markup, StringComparison.Ordinal);
            },
            TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void AvailablePromotions_RenderSourceToTargets_AndLinkToReleaseDetail()
    {
        using var ctx = NewContext(
            new InMemoryConsoleDeployApprovalClient(),
            releaseClient: new StubReleaseClient([Promotion()]));

        var page = ctx.Render<OperateDeployPage>();

        page.WaitForAssertion(
            () =>
            {
                var row = page.Find("[data-promote-proposal='rel-pkg-7']");
                // The proposal links into the governed release detail (where promotion is approved).
                var link = row.QuerySelector("a.operate-deploy-promote-link")!;
                Assert.Equal("/operate/releases/rel-pkg-7", link.GetAttribute("href"));
                // Source → targets and the change count are visible directly on the Deploy page.
                Assert.Contains("staging", row.InnerHtml, StringComparison.Ordinal);
                Assert.Contains("prod", row.InnerHtml, StringComparison.Ordinal);
                Assert.Contains("1 semantic change", row.InnerHtml, StringComparison.Ordinal);
            },
            TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void TrackingServerUpgradeOperation_BindsGovernedOutcome_AndRollsBack()
    {
        var approvalClient = new InMemoryConsoleDeployApprovalClient([SubmittedUpgrade("upgrade-op")]);
        using var ctx = NewContext(
            approvalClient,
            versionClient: new InMemoryConsoleServerVersionClient(new ServerVersionInfo(
                "1.4.2", "v1", "v2", "2", "staging", DateTimeOffset.UtcNow)));

        var page = ctx.Render<OperateDeployPage>();

        // Track the upgrade operation id (the server has no list-all endpoint).
        page.WaitForAssertion(
            () => Assert.NotNull(page.Find("[data-track-operation-id]")),
            TimeSpan.FromSeconds(5));

        page.Find("[data-track-operation-id]").Change("upgrade-op");
        page.Find("[data-track-operation]").Click();

        // The upgrade card now shows the governed outcome panel; rollback requires explicit confirm.
        page.WaitForAssertion(
            () => Assert.NotNull(page.Find("[data-upgrade-outcome] button.operate-deploy-rollback-button")),
            TimeSpan.FromSeconds(5));

        page.Find("[data-upgrade-outcome] button.operate-deploy-rollback-button").Click();
        page.WaitForAssertion(
            () => Assert.NotNull(page.Find("[data-upgrade-outcome] .operate-deploy-confirm")),
            TimeSpan.FromSeconds(5));

        page.Find("[data-upgrade-outcome] button.console-button-danger").Click();
        page.WaitForAssertion(
            () => Assert.Contains("rollback requested", page.Markup, StringComparison.Ordinal),
            TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void TrackingPromotionOperation_RoutesIntoPromotionList_NotUpgradeCard()
    {
        var approvalClient = new InMemoryConsoleDeployApprovalClient([AwaitingPromotion("promo-op")]);
        using var ctx = NewContext(approvalClient);

        var page = ctx.Render<OperateDeployPage>();

        page.WaitForAssertion(
            () => Assert.NotNull(page.Find("[data-track-operation-id]")),
            TimeSpan.FromSeconds(5));

        page.Find("[data-track-operation-id]").Change("promo-op");
        page.Find("[data-track-operation]").Click();

        page.WaitForAssertion(
            () =>
            {
                // The promotion appears in the cross-env promotion list.
                var promoSection = page.Find("#cross-env-promote");
                Assert.Contains("promo-op", promoSection.InnerHtml, StringComparison.Ordinal);
            },
            TimeSpan.FromSeconds(5));
    }

    [Theory]
    [InlineData("Migration", DeployOperationLifecycle.Submitted)]
    [InlineData("CoordinatedRelease", DeployOperationLifecycle.Succeeded)]
    public void LinkedOperationOfAnotherKind_IsOpened(string kind, DeployOperationLifecycle lifecycle)
    {
        var linked = SubmittedUpgrade("linked-op") with { Kind = kind, Lifecycle = lifecycle, RawStatus = lifecycle.ToString() };
        using var ctx = NewContext(new InMemoryConsoleDeployApprovalClient([linked]));

        var page = RenderLinked(ctx, "linked-op");

        page.WaitForAssertion(
            () => Assert.Equal("linked-op", page.Find("[data-selected-operation] h3").TextContent.Trim()),
            TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void LinkedUpgradeThatHasFinished_IsOpened()
    {
        var finished = SubmittedUpgrade("finished-op") with { Lifecycle = DeployOperationLifecycle.Succeeded, RawStatus = "Succeeded" };
        using var ctx = NewContext(new InMemoryConsoleDeployApprovalClient([finished]));

        var page = RenderLinked(ctx, "finished-op");

        page.WaitForAssertion(
            () => Assert.Equal("finished-op", page.Find("[data-upgrade-outcome] h3").TextContent.Trim()),
            TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void LinkedOperationThatIsNotRead_SaysSo_AndTheNextLinkIsOpened()
    {
        using var ctx = NewContext(new InMemoryConsoleDeployApprovalClient([SubmittedUpgrade("next-op")]));
        var page = RenderLinked(ctx, "missing-op");
        page.WaitForAssertion(
            () => Assert.StartsWith(
                "Operation missing-op could not be opened.",
                page.Find("[data-operation-not-opened]").TextContent, StringComparison.Ordinal),
            TimeSpan.FromSeconds(5));

        ctx.Services.GetRequiredService<NavigationManager>().NavigateTo("/operate/deploy?operationId=next-op");

        page.WaitForAssertion(
            () => Assert.Equal("next-op", page.Find("[data-upgrade-outcome] h3").TextContent.Trim()),
            TimeSpan.FromSeconds(5));
        Assert.Empty(page.FindAll("[data-operation-not-opened]"));
    }

    [Fact]
    public async Task ActionOnAnOpenedOperation_KeepsItOpen()
    {
        var newer = SubmittedUpgrade("newer-op") with { UpdatedAt = DateTimeOffset.UtcNow.AddHours(1) };
        using var ctx = NewContext(new InMemoryConsoleDeployApprovalClient([SubmittedUpgrade("opened-op"), newer]));
        var page = RenderLinked(ctx, "newer-op");
        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-upgrade-outcome] h3")), TimeSpan.FromSeconds(5));
        ctx.Services.GetRequiredService<NavigationManager>().NavigateTo("/operate/deploy?operationId=opened-op");
        page.WaitForAssertion(
            () => Assert.Equal("opened-op", page.Find("[data-upgrade-outcome] h3").TextContent.Trim()),
            TimeSpan.FromSeconds(5));

        await page.Find("[data-upgrade-outcome] button.operate-deploy-rollback-button").ClickAsync(new());
        await page.Find("[data-upgrade-outcome] button.console-button-danger").ClickAsync(new());

        Assert.Equal("opened-op", page.Find("[data-upgrade-outcome] h3").TextContent.Trim());
        Assert.Equal("Rollback requested.", page.Find("[data-upgrade-outcome] .operate-deploy-action-message").TextContent.Trim());
    }

    [Fact]
    public async Task ActionInTheUpgradeCard_KeepsTheOpenPromotionAndItsTypedReason()
    {
        const string reason = "[data-promotion-outcome] textarea";
        const string upgrade = "[data-upgrade-outcome]";
        using var ctx = NewContext(new InMemoryConsoleDeployApprovalClient([SubmittedUpgrade("upgrade-op"), AwaitingPromotion("promo-op")]));
        var page = RenderLinked(ctx, "upgrade-op");
        page.WaitForAssertion(() => Assert.NotNull(page.Find($"{upgrade} h3")), TimeSpan.FromSeconds(5));
        ctx.Services.GetRequiredService<NavigationManager>().NavigateTo("/operate/deploy?operationId=promo-op");
        page.WaitForAssertion(() => Assert.NotNull(page.Find(reason)), TimeSpan.FromSeconds(5));
        page.Find("[data-track-operation-id]").Change("promo-op");
        await page.Find("[data-track-operation]").ClickAsync(new());
        page.WaitForAssertion(() => Assert.NotNull(page.Find($"{upgrade} button.operate-deploy-rollback-button")), TimeSpan.FromSeconds(5));
        page.Find(reason).Change("typed for the promotion");

        await page.Find($"{upgrade} button.operate-deploy-rollback-button").ClickAsync(new());
        await page.Find($"{upgrade} button.console-button-danger").ClickAsync(new());

        Assert.Equal("Rollback requested.", page.Find($"{upgrade} .operate-deploy-action-message").TextContent.Trim());
        Assert.Equal("typed for the promotion", page.Find(reason).GetAttribute("value"));
    }

    [Fact]
    public async Task OperationThatCannotBeTracked_SaysSoBesideItsButton()
    {
        using var ctx = NewContext(new InMemoryConsoleDeployApprovalClient());
        var page = ctx.Render<OperateDeployPage>();
        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-track-operation-id]")), TimeSpan.FromSeconds(5));
        page.Find("[data-track-operation-id]").Change("missing-op");

        await page.Find("[data-track-operation]").ClickAsync(new());

        Assert.StartsWith(
            "Operation missing-op could not be opened.",
            page.Find("[data-track-operation-disclosure] [data-operation-not-tracked]").TextContent, StringComparison.Ordinal);
        Assert.Empty(page.FindAll("[data-operation-not-opened]"));
    }

    [Fact]
    public void LinkThatCouldNotBeOpened_IsTriedAgain()
    {
        var approvals = new RecoveringApprovalClient(SubmittedUpgrade("linked-op"));
        using var ctx = NewContext(approvals);
        var page = RenderLinked(ctx, "linked-op");
        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-operation-not-opened]")), TimeSpan.FromSeconds(5));
        Assert.Equal(1, approvals.Reads);

        approvals.IsReachable = true;
        ctx.Services.GetRequiredService<NavigationManager>().NavigateTo("/operate/deploy?operationId=linked-op");

        page.WaitForAssertion(
            () => Assert.Equal("linked-op", page.Find("[data-upgrade-outcome] h3").TextContent.Trim()), TimeSpan.FromSeconds(5));
        Assert.Empty(page.FindAll("[data-operation-not-opened]"));
    }

    [Fact]
    public void LinkToAnOperationThatWasOpenBefore_OpensItAgain()
    {
        const string opened = "[data-selected-operation] h3";
        var linked = SubmittedUpgrade("linked-op") with { Kind = "Migration" };
        var other = SubmittedUpgrade("other-op") with { Kind = "Migration" };
        using var ctx = NewContext(new InMemoryConsoleDeployApprovalClient([linked, other]));
        var page = RenderLinked(ctx, "linked-op");
        page.WaitForAssertion(() => Assert.Equal("linked-op", page.Find(opened).TextContent.Trim()), TimeSpan.FromSeconds(5));
        page.Find("[data-track-operation-id]").Change("other-op");
        page.Find("[data-track-operation]").Click();
        page.WaitForAssertion(() => Assert.Equal("other-op", page.Find(opened).TextContent.Trim()), TimeSpan.FromSeconds(5));
        var navigation = ctx.Services.GetRequiredService<NavigationManager>();
        Assert.EndsWith("/operate/deploy?operationId=other-op", navigation.Uri, StringComparison.Ordinal);

        navigation.NavigateTo("/operate/deploy?operationId=linked-op");

        page.WaitForAssertion(() => Assert.Equal("linked-op", page.Find(opened).TextContent.Trim()), TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task OperationReadAfterThePageWasLeft_DoesNotChangeTheAddress()
    {
        var approvals = new RecoveringApprovalClient(SubmittedUpgrade("tracked-op")) { IsReachable = true };
        using var ctx = NewContext(approvals);
        var page = ctx.Render<OperateDeployPage>();
        page.Find("[data-track-operation-id]").Change("tracked-op");
        approvals.Held = new TaskCompletionSource();
        var tracking = page.Find("[data-track-operation]").ClickAsync(new());
        await ctx.DisposeComponentsAsync();
        var navigation = ctx.Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("/inbox");

        approvals.Held.SetResult();
        await tracking;

        Assert.EndsWith("/inbox", navigation.Uri, StringComparison.Ordinal);
    }

    [Fact]
    public void ListsWithoutAnOpenOperation_SayWhatWasLookedUp()
    {
        using var ctx = NewContext(new InMemoryConsoleDeployApprovalClient());

        var page = ctx.Render<OperateDeployPage>();

        page.WaitForAssertion(() =>
        {
            Assert.Contains(
                "Only the operations of the releases and the ones opened by link or ID are looked up. None of them is open.",
                page.Find("#deploy-approvals").TextContent, StringComparison.Ordinal);
            Assert.Contains(
                "None of the operations of the releases, or opened by link or ID, is an open promotion.",
                page.Find("#cross-env-promote").TextContent, StringComparison.Ordinal);
        }, TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void PlatformReleaseSection_DoesNotPromiseAnApprovalForEveryConvergence()
    {
        using var ctx = NewContext(new InMemoryConsoleDeployApprovalClient());

        var page = ctx.Render<OperateDeployPage>();

        Assert.Contains(
            "The server runs a convergence request directly or asks for an approval first.",
            page.Find("#platform-release").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void ReleasesThatWereNotRead_AreNotShownAsAnEmptyQueue()
    {
        using var ctx = NewContext(new InMemoryConsoleDeployApprovalClient(), releaseClient: new StubReleaseClient([Promotion()]));

        var page = ctx.Render<OperateDeployPage>();

        page.WaitForAssertion(
            () => Assert.Contains(
                "Not every release and its operation could be read, so operations may be missing here.",
                page.Find("#deploy-approvals").TextContent, StringComparison.Ordinal),
            TimeSpan.FromSeconds(5));
    }

    private static GitOpsReleaseProposal Promotion() => new(
        ReleasePackageId: "rel-pkg-7",
        Title: "Promote staging metadata",
        Summary: "Promote 3 semantic resources from staging.",
        SourceEnvironmentId: "staging",
        TargetEnvironmentIds: ["prod"],
        DesiredRevision: "rev-12",
        ChangedResources:
        [
            new GitOpsChangedResource("svc/a", "service", "Service A", [GitOpsChangeClass.Metadata]),
        ],
        RollbackClassification: GitOpsRollbackClassification.MetadataOnly,
        HasBlockingFindings: false);

    private static IRenderedComponent<OperateDeployPage> RenderLinked(BunitContext ctx, string operationId)
    {
        ctx.Services.GetRequiredService<NavigationManager>().NavigateTo($"/operate/deploy?operationId={operationId}");
        return ctx.Render<OperateDeployPage>();
    }

    private static DeployOperationProposal SubmittedUpgrade(string operationId) => new(
        OperationId: operationId,
        Lifecycle: DeployOperationLifecycle.Submitted,
        RawStatus: "Submitted",
        Kind: "Deploy",
        Priority: "normal",
        Service: "honua-server",
        Environment: "staging",
        DesiredRevision: "1.5.0",
        CurrentRevision: "1.4.2",
        Action: "deploy",
        ChangeSummary: "Upgrade honua-server to 1.5.0.",
        RequestedBy: "honua-devops",
        Reason: "server upgrade",
        PrUrl: null,
        CommitSha: null,
        Evidence: [],
        RollbackPlan: new DeployOperationRollbackSummary(
            GitOpsRollbackClassification.SnapshotRequired,
            IsDataAffecting: true,
            RequiresExplicitApproval: true,
            Steps: ["restore prior image"],
            EvidenceRequired: ["image-digest"],
            ApprovalPolicyRef: "policy/rollback-server"),
        Warnings: [],
        BlockingReasons: [],
        CreatedAt: DateTimeOffset.UtcNow.AddMinutes(-3),
        UpdatedAt: DateTimeOffset.UtcNow.AddMinutes(-1));

    private static DeployOperationProposal AwaitingPromotion(string operationId) => SubmittedUpgrade(operationId) with
    {
        Lifecycle = DeployOperationLifecycle.AwaitingApproval,
        RawStatus = "AwaitingApproval",
        Kind = "MetadataRelease",
        Service = "MetadataRelease",
        Environment = "prod",
        RollbackPlan = null,
    };

    private sealed class RecoveringApprovalClient(params DeployOperationProposal[] operations) : IConsoleDeployApprovalClient
    {
        private DeployOperationProposal[] _operations = operations;
        private InMemoryConsoleDeployApprovalClient _reachable = new(operations);
        private readonly InMemoryConsoleDeployApprovalClient _unreachable = new();

        public int Reads { get; private set; }

        public List<string> LookedUp { get; } = [];

        public bool IsReachable { get; set; }

        public bool IsPartlyRead { get; set; }

        public string? UnreadId { get; set; }

        public TaskCompletionSource? Held { get; set; }

        public DeployOperationProposal? SubmitAnswer { get; init; }

        public void Change(DeployOperationProposal operation)
        {
            _operations = [.. _operations.Where(other => other.OperationId != operation.OperationId), operation];
            _reachable = new(_operations);
        }

        private InMemoryConsoleDeployApprovalClient Current => IsReachable ? _reachable : _unreachable;

        public async Task<OperateSectionResult<DeployOperationProposal>> GetOperationAsync(string operationId, CancellationToken cancellationToken = default)
        {
            Reads++;
            if (Held is { } held) await held.Task;
            return await (operationId == UnreadId ? _unreachable : Current).GetOperationAsync(operationId, cancellationToken);
        }

        public Task<OperateSectionResult<IReadOnlyList<DeployOperationProposal>>> ListPendingAsync(
            IReadOnlyList<string> operationIds, CancellationToken cancellationToken = default)
        {
            LookedUp.AddRange(operationIds);
            if (!IsPartlyRead) return Current.ListPendingAsync(operationIds, cancellationToken);
            IsReachable = UnreadId is not null;
            return Task.FromResult(OperateSectionResult<IReadOnlyList<DeployOperationProposal>>.Allowed([], true, "One could not be read."));
        }

        public Task<OperateSectionResult<ConsoleDeployApprovalReview>> OpenSubmitReviewAsync(
            string operationId, CancellationToken cancellationToken = default) =>
            Current.OpenSubmitReviewAsync(operationId, cancellationToken);

        public Task<OperateSectionResult<DeployOperationProposal>> SubmitAsync(
            ConsoleDeployApprovalReview review, string? reason, CancellationToken cancellationToken = default)
        {
            if (SubmitAnswer is not { } answer) return Current.SubmitAsync(review, reason, cancellationToken);
            Change(answer);
            return Task.FromResult(OperateSectionResult<DeployOperationProposal>.Allowed(answer));
        }

        public Task<OperateSectionResult<DeployOperationProposal>> RollbackAsync(
            string operationId, string? reason, CancellationToken cancellationToken = default) =>
            Current.RollbackAsync(operationId, reason, cancellationToken);
    }

    private sealed class StubReleaseClient(IReadOnlyList<GitOpsReleaseProposal> proposals)
        : IConsoleGitOpsReleaseClient
    {
        public IReadOnlyList<GitOpsReleaseProposal> Proposals { get; set; } = proposals;

        public Queue<TaskCompletionSource<OperateSectionResult<IReadOnlyList<GitOpsReleaseProposal>>>> HeldProposals { get; } = new();

        public GitOpsReleaseDetail? Detail { get; init; }

        public string? Failure { get; set; }

        public Exception? DetailFailure { get; init; }

        public Task<OperateSectionResult<IReadOnlyList<GitOpsReleaseProposal>>> GetReleaseProposalsAsync(
            CancellationToken cancellationToken = default) =>
            HeldProposals.TryDequeue(out var held) ? held.Task : Task.FromResult(Failure is null
                ? OperateSectionResult<IReadOnlyList<GitOpsReleaseProposal>>.Allowed(Proposals)
                : OperateSectionResult<IReadOnlyList<GitOpsReleaseProposal>>.Denied(OperateSectionStatus.Unavailable, Failure));

        public Task<OperateSectionResult<GitOpsReleaseProposal>> GetReleaseProposalAsync(
            string releasePackageId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(OperateSectionResult<GitOpsReleaseProposal>.Denied(
                OperateSectionStatus.Missing,
                "Release not found."));

        public Task<OperateSectionResult<GitOpsReleaseDetail>> GetReleaseDetailAsync(
            string releasePackageId,
            CancellationToken cancellationToken = default) =>
            DetailFailure is not null ? Task.FromException<OperateSectionResult<GitOpsReleaseDetail>>(DetailFailure)
                : Task.FromResult(Detail is null
                    ? OperateSectionResult<GitOpsReleaseDetail>.Denied(OperateSectionStatus.Missing, "Release not found.")
                    : OperateSectionResult<GitOpsReleaseDetail>.Allowed(Detail));

        public Task<OperateSectionResult<GitOpsCoordinatedRelease>> GetCoordinatedReleaseAsync(
            string releasePackageId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(OperateSectionResult<GitOpsCoordinatedRelease>.Denied(
                OperateSectionStatus.Missing,
                "No coordinated release."));
    }

    private sealed class EmptyReleaseClient : IConsoleGitOpsReleaseClient
    {
        public Task<OperateSectionResult<IReadOnlyList<GitOpsReleaseProposal>>> GetReleaseProposalsAsync(
            CancellationToken cancellationToken = default) =>
            Task.FromResult(OperateSectionResult<IReadOnlyList<GitOpsReleaseProposal>>.Allowed(
                (IReadOnlyList<GitOpsReleaseProposal>)[]));

        public Task<OperateSectionResult<GitOpsReleaseProposal>> GetReleaseProposalAsync(
            string releasePackageId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(OperateSectionResult<GitOpsReleaseProposal>.Denied(
                OperateSectionStatus.Missing,
                "Release not found."));

        public Task<OperateSectionResult<GitOpsReleaseDetail>> GetReleaseDetailAsync(
            string releasePackageId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(OperateSectionResult<GitOpsReleaseDetail>.Denied(
                OperateSectionStatus.Missing,
                "Release not found."));

        public Task<OperateSectionResult<GitOpsCoordinatedRelease>> GetCoordinatedReleaseAsync(
            string releasePackageId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(OperateSectionResult<GitOpsCoordinatedRelease>.Denied(
                OperateSectionStatus.Missing,
                "No coordinated release."));
    }
}
