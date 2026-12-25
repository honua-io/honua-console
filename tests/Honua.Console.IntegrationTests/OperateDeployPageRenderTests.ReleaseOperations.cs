using Honua.Console.Shell.Models;

namespace Honua.Console.IntegrationTests;

public sealed partial class OperateDeployPageRenderTests
{
    internal static DeployOperationProposal OperationOfRelease(string status) => AwaitingPromotion("op-9") with
    {
        Lifecycle = DeployOperationPresentation.MapLifecycle(status),
        RawStatus = status,
    };
}
