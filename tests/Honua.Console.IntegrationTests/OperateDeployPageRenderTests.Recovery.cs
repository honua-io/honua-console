using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed partial class OperateDeployPageRenderTests
{
    [Theory]
    [InlineData("Deploy", "MetadataRelease")]
    [InlineData("MetadataRelease", "Deploy")]
    [InlineData("Migration", "Deploy")]
    public async Task OpenRecoveryRequest_IsKeptWhileAnotherOperationIsSelected(string kind, string otherKind)
    {
        var answer = new TaskCompletionSource<OperateSectionResult<OpsFindingProposeResponse>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var stuck = OperationOfRelease("ManualInterventionRequired") with { OperationId = "op-1", Kind = kind };
        var other = OperationOfRelease("Reconciling") with { Kind = otherKind };
        using var ctx = NewContext(new InMemoryConsoleDeployApprovalClient([stuck, other]));
        ctx.Services.AddSingleton<IConsoleOpsFindingsClient>(new ScriptedFindingsClient
        {
            Current = ScriptedFindingsClient.RecoveryFinding(),
            Pending = answer.Task,
        });
        var page = ctx.Render<OperateDeployPage>();
        await TrackAsync(page, "op-1");
        var proposing = page.Find("[data-propose-recovery]").ClickAsync(new());

        await TrackAsync(page, "op-9");
        Assert.Contains(page.FindComponents<OperateDeploymentApprovalPanel>(), panel => panel.Instance.OperationId == "op-9");
        await TrackAsync(page, "op-1");

        Assert.True(page.Find("[data-propose-recovery]").HasAttribute("disabled"));
        Assert.Equal("The recovery was requested. The server has not answered yet.", page.Find("[data-recovery-waiting]").TextContent.Trim());

        answer.SetResult(ScriptedFindingsClient.Created());
        await proposing;

        page.WaitForAssertion(
            () => Assert.NotNull(page.Find("[data-recovery-proposal] [data-correlation-id='prop-1']")), TimeSpan.FromSeconds(5));
    }
}
