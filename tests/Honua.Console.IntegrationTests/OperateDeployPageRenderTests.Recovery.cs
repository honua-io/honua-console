using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed partial class OperateDeployPageRenderTests
{
    [Fact]
    public async Task OpenRecoveryRequest_IsKeptWhileAPromotionIsSelected()
    {
        var answer = new TaskCompletionSource<OperateSectionResult<OpsFindingProposeResponse>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var stuck = OperationOfRelease("ManualInterventionRequired") with { OperationId = "op-1", Kind = "Deploy" };
        using var ctx = NewContext(new InMemoryConsoleDeployApprovalClient([stuck, OperationOfRelease("Reconciling")]));
        ctx.Services.AddSingleton<IConsoleOpsFindingsClient>(new ScriptedFindingsClient
        {
            Current = ScriptedFindingsClient.RecoveryFinding(),
            Pending = answer.Task,
        });
        var page = ctx.Render<OperateDeployPage>();
        await TrackAsync(page, "op-1");
        var proposing = page.Find("[data-propose-recovery]").ClickAsync(new());

        await TrackAsync(page, "op-9");
        Assert.NotNull(page.Find("[data-promotion-outcome] h3"));
        await TrackAsync(page, "op-1");

        Assert.True(page.Find("[data-propose-recovery]").HasAttribute("disabled"));
        Assert.Equal("The recovery was requested. The server has not answered yet.", page.Find("[data-recovery-waiting]").TextContent.Trim());

        answer.SetResult(ScriptedFindingsClient.Created());
        await proposing;

        page.WaitForAssertion(
            () => Assert.NotNull(page.Find("[data-recovery-proposal] [data-correlation-id='prop-1']")), TimeSpan.FromSeconds(5));
    }
}
