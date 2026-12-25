using Bunit;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed partial class OperateReleasesPageRenderTests
{
    [Theory]
    [InlineData(50, "50 or more")]
    [InlineData(49, "49")]
    public void ReleaseList_CountsOnlyWhatWasRead(int releases, string expected)
    {
        using var ctx = NewContext(ReleaseServer.Client(releases), new InMemoryConsoleDeployApprovalClient([]));
        ConfigurePresentation(ctx, enabled: true);

        var page = ctx.Render<OperateReleasesPage>();

        page.WaitForAssertion(() => Assert.Equal(expected, page.Find("#proposals .console-metric-value").TextContent), TimeSpan.FromSeconds(5));
        Assert.Equal(releases == 50 ? 1 : 0, page.FindAll("#proposals [data-releases-partial]").Count);
    }

    [Fact]
    public async Task ReleaseDetail_IsReadAgainUntilItReportsItsFinishedDeployOperation()
    {
        var release = WithDeployOperation("Reconciling");
        var current = release;
        var approvals = new ScriptedApprovalClient(DeployOperation("Reconciling"));
        using var rendered = RenderDetail(new StubReleaseClient { Detail = _ => OperateSectionResult<GitOpsReleaseDetail>.Allowed(current) }, approvals);
        var panel = rendered.Page.FindComponent<OperateDeploymentApprovalPanel>().Instance;

        await rendered.Page.InvokeAsync(() => panel.OnStatusChanged.InvokeAsync(DeployOperation("Succeeded")));
        Assert.Equal(
            "The deploy operation was read as succeeded. The release itself was last read as reconciling.",
            rendered.Page.Find("[data-deploy-ahead]").TextContent.Trim());

        current = WithDeployOperation("Succeeded");
        await rendered.Page.InvokeAsync(() => panel.OnStatusChanged.InvokeAsync(DeployOperation("Succeeded")));
        Assert.Equal("applied", Stage(rendered.Page));
        Assert.Empty(rendered.Page.FindAll("[data-deploy-ahead]"));
    }

    [Theory]
    [InlineData(null, "The releases could not be read.")]
    [InlineData("package-1", "The release could not be read.")]
    public async Task ReadThatBreaksOff_IsNotShownAsStillLoading(string? releaseId, string expected)
    {
        using var ctx = NewContext(
            new StubReleaseClient { AsyncProposals = BreakOff<IReadOnlyList<GitOpsReleaseProposal>>, AsyncDetail = _ => BreakOff<GitOpsReleaseDetail>() },
            new InMemoryConsoleDeployApprovalClient([]));
        var capabilities = new LateCapabilityManifest();
        ctx.Services.AddSingleton<IConsoleCapabilityManifest>(capabilities);
        var page = ctx.Render<OperateReleasesPage>(p => p.Add(x => x.SelectedReleaseId, releaseId));

        await page.InvokeAsync(capabilities.Complete);

        page.WaitForAssertion(() => Assert.Contains(expected, page.Markup, StringComparison.Ordinal), TimeSpan.FromSeconds(5));
    }

    private static async Task<OperateSectionResult<T>> BreakOff<T>()
    {
        await Task.Yield();
        throw new IOException("The connection was closed.");
    }

    private static GitOpsReleaseDetail WithDeployOperation(string status)
    {
        var release = BuildDetail(blocked: false);
        return release with { Operation = release.Operation! with { DeployOperationId = "deploy-9", Status = status } };
    }

    private static DeployOperationProposal DeployOperation(string status) =>
        OperateDeployPageRenderTests.OperationOfRelease(status) with { OperationId = "deploy-9" };
}
