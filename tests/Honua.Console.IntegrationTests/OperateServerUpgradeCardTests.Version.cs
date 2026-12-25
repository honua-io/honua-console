using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.IntegrationTests;

public sealed partial class OperateServerUpgradeCardTests
{
    [Theory]
    [InlineData(OperateSectionStatus.Allowed, "1.5.0", 0)]
    [InlineData(OperateSectionStatus.Unavailable, "1.4.2", 1)]
    public async Task CurrentVersion_IsReadAgainWhenTheUpgradeHasEnded(OperateSectionStatus reread, string expected, int notices)
    {
        var versions = new SequencedVersionClient(
            OperateSectionResult<ServerVersionInfo>.Allowed(Version("1.4.2")),
            reread == OperateSectionStatus.Allowed
                ? OperateSectionResult<ServerVersionInfo>.Allowed(Version("1.5.0"))
                : OperateSectionResult<ServerVersionInfo>.Denied(reread, "not reachable"));
        var approvals = new ScriptedApprovalClient(Operation(DeployOperationLifecycle.Reconciling));
        using var ctx = NewContext(versions, approvals);
        var card = RenderVerifyCard(ctx);
        card.WaitForAssertion(() => Assert.NotNull(card.Find("[data-upgrade-outcome] h3")), TimeSpan.FromSeconds(5));
        var panel = card.FindComponent<OperateDeploymentApprovalPanel>().Instance;

        await card.InvokeAsync(() => panel.OnStatusChanged.InvokeAsync(Operation(DeployOperationLifecycle.Succeeded)));

        Assert.Equal(expected, card.Find("[data-detected-version]").TextContent);
        Assert.Equal(notices, card.FindAll("[data-not-read-again]").Count);
    }

    [Fact]
    public void VersionDetails_NameTheRouteThatTheVersionIsReadFrom()
    {
        using var ctx = NewContext(new InMemoryConsoleServerVersionClient(Version("1.4.2")));
        var card = ctx.Render<OperateServerUpgradeCard>();

        card.WaitForAssertion(
            () => Assert.Equal(
                $"GET /{ServerVersionAdminRoutes.Manifest()}",
                card.Find(".operate-upgrade-details dd").TextContent),
            TimeSpan.FromSeconds(5));
    }

    private sealed class SequencedVersionClient(params OperateSectionResult<ServerVersionInfo>[] results) : IConsoleServerVersionClient
    {
        private int _index;

        public Task<OperateSectionResult<ServerVersionInfo>> GetServerVersionAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(results[Math.Min(_index++, results.Length - 1)]);
    }
}
