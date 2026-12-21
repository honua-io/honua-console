using Bunit;
using Honua.Console.Shell.Layout;

namespace Honua.Console.Shell.Tests.Components;

public sealed class ConsoleConversationDrawerTests
{
    [Fact]
    public void LegacyHostDrawerRendersWorkspaceControls()
    {
        using var context = new BunitContext();
        var drawer = context.Render<ConsoleConversationDrawer>();

        Assert.Single(drawer.FindAll("[data-agent-workspace]"));
        Assert.Single(drawer.FindAll("[data-workspace-prompt]"));
        Assert.Single(drawer.FindAll("[data-workspace-connect]"));
        Assert.Single(drawer.FindAll("[data-conversation-close]"));
    }
}
