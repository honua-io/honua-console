using Bunit;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed partial class OperateDeployPageRenderTests
{
    [Fact]
    public async Task ReleasesAndTheirOperations_StayWhenTheyCannotBeReadAgain()
    {
        var release = OperateReleasesPageRenderTests.BuildDetail(blocked: false);
        var releases = new StubReleaseClient([release.Proposal]) { Detail = release };
        var approvals = new RecoveringApprovalClient(OperationOfRelease("Reconciling")) { IsReachable = true };
        using var ctx = NewContext(approvals, releaseClient: releases);
        var page = ctx.Render<OperateDeployPage>();
        page.WaitForAssertion(() => Assert.NotNull(page.Find("#deploy-approvals .operate-deploy-proposal-id")), TimeSpan.FromSeconds(5));
        releases.Failure = "not reachable";

        await TrackAsync(page, "op-9");
        Assert.Equal("op-9", page.Find("#deploy-approvals .operate-deploy-proposal-id").TextContent.Trim());
        approvals.IsPartlyRead = true;
        await TrackAsync(page, "op-9");

        Assert.NotNull(page.Find("[data-promote-available]"));
        Assert.Contains(LastReadNotice.Text, page.Find("#cross-env-promote > [data-not-read-again]").TextContent, StringComparison.Ordinal);
        Assert.Equal("op-9", page.Find("#cross-env-promote .operate-deploy-proposal-id").TextContent.Trim());
        Assert.Equal("op-9", page.Find("#deploy-approvals .operate-deploy-proposal-id").TextContent.Trim());
        Assert.Contains(LastReadNotice.Text, page.Find("#deploy-approvals").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Releases_AreReadWhenTheCapabilitiesAreKnownLate()
    {
        using var ctx = NewContext(new InMemoryConsoleDeployApprovalClient([OperationOfRelease("Reconciling")]), releaseClient: ReleaseWith("Reconciling"));
        var capabilities = new LateCapabilityManifest();
        ctx.Services.AddSingleton<IConsoleCapabilityManifest>(capabilities);
        var page = ctx.Render<OperateDeployPage>();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("#deploy-approvals")), TimeSpan.FromSeconds(5));

        await page.InvokeAsync(capabilities.Complete);

        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-promote-available]")), TimeSpan.FromSeconds(5));
        Assert.Equal("op-9", page.Find("#cross-env-promote .operate-deploy-proposal-id").TextContent.Trim());
    }

    [Fact]
    public async Task ReleaseReadThatBreaksOff_DoesNotLookLikeNoOpenOperation()
    {
        var release = OperateReleasesPageRenderTests.BuildDetail(blocked: false).Proposal;
        using var ctx = NewContext(
            new InMemoryConsoleDeployApprovalClient([]),
            releaseClient: new StubReleaseClient([release]) { DetailFailure = new IOException("The connection was closed.") });
        var capabilities = new LateCapabilityManifest();
        ctx.Services.AddSingleton<IConsoleCapabilityManifest>(capabilities);
        var page = ctx.Render<OperateDeployPage>();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("#deploy-approvals")), TimeSpan.FromSeconds(5));
        await page.InvokeAsync(capabilities.Complete);

        await page.InvokeAsync(capabilities.Complete);

        Assert.DoesNotContain("None of them is open.", page.Find("#deploy-approvals").TextContent, StringComparison.Ordinal);
        Assert.Contains(GitOpsReleasePresentation.OperationsMayBeMissing, page.Find("#deploy-approvals").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OperationsThatCouldNotAllBeReadAgain_AreSaidToBeMixed()
    {
        var approvals = new RecoveringApprovalClient(OperationOfRelease("Reconciling"), OperationOfRelease("Reconciling") with { OperationId = "op-10" })
        {
            IsReachable = true,
        };
        using var ctx = NewContext(approvals, releaseClient: ReleaseWith("Reconciling"));
        var page = ctx.Render<OperateDeployPage>();
        page.WaitForAssertion(() => Assert.NotNull(page.Find("#deploy-approvals .operate-deploy-proposal-id")), TimeSpan.FromSeconds(5));
        await TrackAsync(page, "op-10");
        approvals.UnreadId = "op-9";
        approvals.IsPartlyRead = true;

        await TrackAsync(page, "op-10");

        Assert.Equal(2, page.FindAll("#deploy-approvals .operate-deploy-proposal-id").Count);
        Assert.Contains("The ones that could not are shown as they were last read.", page.Find("#deploy-approvals").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Lists_ShowTheStateThatThePanelRead()
    {
        const string rowState = ".operate-deploy-proposal-row .console-status";
        var listed = OperationOfRelease("Reconciling");
        using var ctx = NewContext(
            new InMemoryConsoleDeployApprovalClient([listed]),
            releaseClient: ReleaseWith("Reconciling"),
            deployOperationsClient: new InMemoryConsoleDeployOperationsClient([listed]));
        var page = ctx.Render<OperateDeployPage>();
        page.WaitForAssertion(() => Assert.NotNull(page.Find("#cross-env-promote .operate-deploy-proposal-select")), TimeSpan.FromSeconds(5));
        page.Find("#cross-env-promote .operate-deploy-proposal-select").Click();
        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-promotion-outcome] h3")), TimeSpan.FromSeconds(5));
        var panel = page.FindComponents<OperateDeploymentApprovalPanel>().Single(p => p.Instance.OperationId == "op-9").Instance;

        await page.InvokeAsync(() => panel.OnStatusChanged.InvokeAsync(
            OperationOfRelease("RollbackRequested") with { UpdatedAt = listed.UpdatedAt.AddMinutes(1) }));

        foreach (var section in new[] { "#all-operations", "#cross-env-promote", "#deploy-approvals" })
        {
            Assert.Equal("rollback requested", page.Find($"{section} {rowState}").TextContent.Trim());
        }

        await page.InvokeAsync(() => panel.OnStatusChanged.InvokeAsync(
            OperationOfRelease("RolledBack") with { UpdatedAt = listed.UpdatedAt.AddMinutes(2) }));

        Assert.Equal("rolled back", page.Find($"#all-operations {rowState}").TextContent.Trim());
        Assert.Contains("None of them is open.", page.Find("#deploy-approvals").TextContent, StringComparison.Ordinal);
    }
}
