using Bunit;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed partial class OperateReleasesPageRenderTests
{
    private const string ReadWithoutOperation =
        "The release was read again, but without its operation. What is shown is from the read before that.";

    [Theory]
    [InlineData("Submitted")]
    [InlineData("Reconciling")]
    [InlineData("RollbackRequested")]
    [InlineData("ManualInterventionRequired")]
    public void ReleaseList_ShowsTheOpenOperationOfARelease(string status)
    {
        var release = BuildDetail(blocked: false);
        var releases = new StubReleaseClient
        {
            Proposals = OperateSectionResult<IReadOnlyList<GitOpsReleaseProposal>>.Allowed([release.Proposal]),
            Detail = _ => OperateSectionResult<GitOpsReleaseDetail>.Allowed(release with { Operation = release.Operation! with { Status = status } }),
        };

        using var rendered = RenderList(releases, OperateDeployPageRenderTests.OperationOfRelease(status));

        rendered.Page.WaitForAssertion(
            () => Assert.Equal("op-9", rendered.Page.Find("#deploy-approvals .operate-deploy-proposal-id").TextContent.Trim()),
            TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void ReleaseList_SaysThatAFullPageMayNotBeAllReleases()
    {
        using var rendered = RenderList(ReleaseServer.Client(releases: 50));

        rendered.Page.WaitForAssertion(
            () => Assert.Contains(
                "Only the first 50 releases were read. The server may have more. Operations of other releases are not shown here.",
                rendered.Page.Find("#deploy-approvals").TextContent, StringComparison.Ordinal),
            TimeSpan.FromSeconds(5));
        Assert.Equal(
            "Only the first 50 releases were read. The server may have more.",
            rendered.Page.Find("#proposals [data-releases-partial]").TextContent.Trim());
    }

    [Fact]
    public void ReleaseList_SaysThatNoOperationIsOpen_WhenEveryReleaseWasRead()
    {
        using var rendered = RenderList(ReleaseServer.Client(releases: 49));

        rendered.Page.WaitForAssertion(
            () => Assert.Contains(
                "None of the operations of the releases on this page is open.",
                rendered.Page.Find("#deploy-approvals").TextContent, StringComparison.Ordinal),
            TimeSpan.FromSeconds(5));
        Assert.Empty(rendered.Page.FindAll("[data-releases-partial]"));
    }

    [Fact]
    public async Task ReleaseDetail_RollsBackItsOwnOperation_AndShowsTheNewStage()
    {
        var release = BuildDetail(blocked: false);
        var status = "Succeeded";
        var releases = new StubReleaseClient
        {
            Detail = _ => OperateSectionResult<GitOpsReleaseDetail>.Allowed(release with { Operation = release.Operation! with { Status = status } }),
        };
        using var rendered = RenderDetail(
            releases, new InMemoryConsoleDeployApprovalClient([OperateDeployPageRenderTests.OperationOfRelease(status)]));
        var page = rendered.Page;
        page.WaitForAssertion(() => Assert.NotNull(page.Find("#deploy-approval button.operate-deploy-rollback-button")), TimeSpan.FromSeconds(5));
        status = "RollbackRequested";

        await RollBackAsync(page);

        Assert.Equal("rollback requested", Stage(page));
        Assert.Equal("Rollback requested.", page.Find("#deploy-approval .operate-deploy-action-message").TextContent.Trim());
    }

    [Theory]
    [InlineData("package", LastReadNotice.Text)]
    [InlineData("operation", ReadWithoutOperation)]
    [InlineData("missing operation", ReadWithoutOperation)]
    public async Task ReleaseDetail_KeepsTheAnswerAndTheReleaseWhenItCannotBeReadAgain(string unread, string notice)
    {
        var release = BuildDetail(blocked: false);
        var current = OperateSectionResult<GitOpsReleaseDetail>.Allowed(release);
        var releases = new StubReleaseClient { Detail = _ => current };
        using var rendered = RenderDetail(
            releases, new InMemoryConsoleDeployApprovalClient([OperateDeployPageRenderTests.OperationOfRelease("Reconciling")]));
        var page = rendered.Page;
        page.WaitForAssertion(() => Assert.NotNull(page.Find("#deploy-approval button.operate-deploy-rollback-button")), TimeSpan.FromSeconds(5));
        current = unread switch
        {
            "package" => OperateSectionResult<GitOpsReleaseDetail>.Denied(OperateSectionStatus.Unavailable, "not reachable"),
            "operation" => OperateSectionResult<GitOpsReleaseDetail>.Allowed(
                release with { Operation = null, OperationStatus = OperateSectionStatus.Unavailable }),
            _ => OperateSectionResult<GitOpsReleaseDetail>.Allowed(
                release with { Operation = null, OperationStatus = OperateSectionStatus.Missing }),
        };

        await RollBackAsync(page);

        Assert.Equal("Rollback requested.", page.Find("#deploy-approval .operate-deploy-action-message").TextContent.Trim());
        Assert.Equal(notice, page.Find("[data-not-read-again]").TextContent.Trim());
        Assert.Contains("Promote parcels", page.Markup, StringComparison.Ordinal);
        Assert.Equal("rollback requested", Stage(page));
    }

    [Fact]
    public async Task ReleaseDetail_ShowsTheStateThatThePanelReadAfterAnUnclearAnswer()
    {
        var release = BuildDetail(blocked: false);
        var releases = new StubReleaseClient
        {
            Detail = _ => OperateSectionResult<GitOpsReleaseDetail>.Allowed(
                release with { Operation = release.Operation! with { Status = "Succeeded" } }),
        };
        var approvals = new ScriptedApprovalClient(OperateDeployPageRenderTests.OperationOfRelease("Succeeded"));
        approvals.Rollback = () =>
        {
            approvals.Current = OperateSectionResult<DeployOperationProposal>.Allowed(OperateDeployPageRenderTests.OperationOfRelease("RolledBack"));
            return OperateSectionResult<DeployOperationProposal>.Denied(OperateSectionStatus.Unavailable, "Actuation failed.");
        };
        using var rendered = RenderDetail(releases, approvals);
        Assert.Equal("applied", Stage(rendered.Page));

        await RollBackAsync(rendered.Page);

        Assert.Equal("rolled back", Stage(rendered.Page));
        Assert.Contains("RolledBack", rendered.Page.Find("#timeline .operate-release-opmeta").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void ReleaseDetail_FollowsTheStateThatThePanelPolls()
    {
        var release = BuildDetail(blocked: false);
        var approvals = new ScriptedApprovalClient(OperateDeployPageRenderTests.OperationOfRelease("Reconciling"));
        using var rendered = RenderDetail(
            new StubReleaseClient { Detail = _ => OperateSectionResult<GitOpsReleaseDetail>.Allowed(release) }, approvals);
        Assert.Equal("reconciling", Stage(rendered.Page));

        approvals.Current = OperateSectionResult<DeployOperationProposal>.Allowed(OperateDeployPageRenderTests.OperationOfRelease("Succeeded"));

        rendered.Page.WaitForAssertion(() => Assert.Equal("applied", Stage(rendered.Page)), TimeSpan.FromSeconds(15));
    }

    [Theory]
    [InlineData(OperateSectionStatus.Unavailable, "could not be read", "is not known")]
    [InlineData(OperateSectionStatus.Missing, "There is no release operation", "so there is no rollback plan.")]
    public void ReleaseDetail_TellsAnUnreadOperationFromNone(OperateSectionStatus status, string state, string plan)
    {
        using var rendered = RenderDetail(BuildDetail(blocked: false) with { Operation = null, OperationStatus = status });

        Assert.Contains(state, rendered.Page.Find("#pr-preview .operate-pr-note").TextContent, StringComparison.Ordinal);
        Assert.Contains(state, rendered.Page.Find("#rollback").TextContent, StringComparison.Ordinal);
        Assert.Contains(plan, rendered.Page.Find("#rollback").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReleaseDetail_IsReadWhenTheCapabilitiesAreKnownLate()
    {
        var release = BuildDetail(blocked: false);
        using var ctx = NewContext(
            new StubReleaseClient { Detail = _ => OperateSectionResult<GitOpsReleaseDetail>.Allowed(release) },
            new InMemoryConsoleDeployApprovalClient([OperateDeployPageRenderTests.OperationOfRelease("Reconciling")]));
        var capabilities = new LateCapabilityManifest();
        ctx.Services.AddSingleton<IConsoleCapabilityManifest>(capabilities);
        var page = ctx.Render<OperateReleasesPage>(p => p.Add(x => x.SelectedReleaseId, release.Proposal.ReleasePackageId));

        await page.InvokeAsync(capabilities.Complete);

        page.WaitForAssertion(() => Assert.Equal("reconciling", Stage(page)), TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task ReleaseList_WhoseDetailReadBreaksOff_DoesNotSayThatNoOperationIsOpen()
    {
        using var ctx = NewContext(
            new StubReleaseClient
            {
                Proposals = OperateSectionResult<IReadOnlyList<GitOpsReleaseProposal>>.Allowed([BuildDetail(blocked: false).Proposal]),
                Detail = _ => throw new IOException("The connection was closed."),
            },
            new InMemoryConsoleDeployApprovalClient([]));
        var capabilities = new LateCapabilityManifest();
        ctx.Services.AddSingleton<IConsoleCapabilityManifest>(capabilities);
        var page = ctx.Render<OperateReleasesPage>();
        await page.InvokeAsync(capabilities.Complete);

        await page.InvokeAsync(capabilities.Complete);

        Assert.Contains("The operations of the releases could not be read.", page.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("is open", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReleaseDetail_IsNotReplacedByAnOlderReadThatEndsLater()
    {
        var release = BuildDetail(blocked: false);
        var older = new TaskCompletionSource<OperateSectionResult<GitOpsReleaseDetail>>();
        var newer = new TaskCompletionSource<OperateSectionResult<GitOpsReleaseDetail>>();
        var reads = new Queue<Task<OperateSectionResult<GitOpsReleaseDetail>>>(
            [Task.FromResult(Titled(release, "First read")), older.Task, newer.Task]);
        var approvals = new ScriptedApprovalClient(OperateDeployPageRenderTests.OperationOfRelease("Reconciling"));
        using var rendered = RenderDetail(new StubReleaseClient { AsyncDetail = _ => reads.Count > 1 ? reads.Dequeue() : reads.Peek() }, approvals);
        var panel = rendered.Page.FindComponent<OperateDeploymentApprovalPanel>().Instance;
        var showOlder = rendered.Page.InvokeAsync(() => panel.OnStatusChanged.InvokeAsync(OperateDeployPageRenderTests.OperationOfRelease("RollbackRequested")));
        var showNewer = rendered.Page.InvokeAsync(() => panel.OnStatusChanged.InvokeAsync(OperateDeployPageRenderTests.OperationOfRelease("RolledBack")));

        newer.SetResult(Titled(release, "Newer read"));
        await showNewer;
        older.SetResult(Titled(release, "Older read"));
        await showOlder;

        Assert.Contains("Newer read", rendered.Page.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("Older read", rendered.Page.Markup, StringComparison.Ordinal);
    }

    private static OperateSectionResult<GitOpsReleaseDetail> Titled(GitOpsReleaseDetail release, string title) =>
        OperateSectionResult<GitOpsReleaseDetail>.Allowed(release with { Proposal = release.Proposal with { Title = title } });

    private static string Stage(IRenderedComponent<OperateReleasesPage> page) =>
        page.Find(".operate-release-title-row .console-status").TextContent.Trim();

    private static async Task RollBackAsync(IRenderedComponent<OperateReleasesPage> page)
    {
        await page.Find("#deploy-approval button.operate-deploy-rollback-button").ClickAsync(new());
        await page.Find("#deploy-approval button.console-button-danger").ClickAsync(new());
    }

    private static RenderedRelease RenderList(IConsoleGitOpsReleaseClient releases, params DeployOperationProposal[] operations)
    {
        var ctx = NewContext(releases, new InMemoryConsoleDeployApprovalClient(operations));
        return new RenderedRelease(ctx, ctx.Render<OperateReleasesPage>());
    }

    private static RenderedRelease RenderDetail(IConsoleGitOpsReleaseClient releases, IConsoleDeployApprovalClient approvals)
    {
        var ctx = NewContext(releases, approvals);
        ctx.JSInterop.SetupModule(ConsoleOverlayFocusTrap.ModulePath).Mode = JSRuntimeMode.Loose;
        var page = ctx.Render<OperateReleasesPage>(p => p.Add(x => x.SelectedReleaseId, BuildDetail(blocked: false).Proposal.ReleasePackageId));
        page.WaitForAssertion(() => Assert.NotNull(page.Find(".operate-release-title-row .console-status")), TimeSpan.FromSeconds(5));
        return new RenderedRelease(ctx, page);
    }

    private static BunitContext NewContext(IConsoleGitOpsReleaseClient releases, IConsoleDeployApprovalClient approvals)
    {
        var ctx = new BunitContext();
        ConfigurePresentation(ctx, enabled: false);
        ctx.Services.AddSingleton(releases);
        ctx.Services.AddSingleton(approvals);
        ctx.Services.AddSingleton(ConsoleCapabilityTestManifest.All);
        return ctx;
    }
}
