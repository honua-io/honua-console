using Bunit;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed partial class DeployApprovalOutcomeRenderTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private static IRenderedComponent<OperateDeploymentApprovalPanel> Render(
        BunitContext ctx, IConsoleDeployApprovalClient client, TimeSpan? pollInterval = null)
    {
        ctx.JSInterop.SetupModule(ConsoleOverlayFocusTrap.ModulePath).Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton<IConsoleDeployApprovalClient>(client);
        return ctx.Render<OperateDeploymentApprovalPanel>(p => p
            .Add(x => x.OperationId, "op-1")
            .Add(x => x.PollInterval, pollInterval));
    }

    private static string Text(AngleSharp.Dom.IElement element) => string.Join(' ', element.ChildNodes
        .Where(node => node.NodeName != "BUTTON")
        .SelectMany(node => node.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));

    private static OperateSectionResult<DeployOperationProposal> Allowed(DeployOperationProposal operation) =>
        OperateSectionResult<DeployOperationProposal>.Allowed(operation);

    private static DeployOperationProposal In(DeployOperationLifecycle lifecycle) =>
        Operation() with { Lifecycle = lifecycle, RawStatus = lifecycle.ToString() };

    private static DeployOperationProposal Operation() => new(
        "op-1", DeployOperationLifecycle.Succeeded, "Succeeded", "Deploy", "normal", "roads", "prod", "rev-2", "rev-1", "deploy",
        "Deploy roads", null, null, null, null, [], null, [], [], DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch);
}
