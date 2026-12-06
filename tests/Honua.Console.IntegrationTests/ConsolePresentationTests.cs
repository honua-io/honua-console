using Bunit;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Layout;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed class ConsolePresentationTests
{
    [Theory]
    [InlineData(null)]
    [InlineData(false)]
    [InlineData(true)]
    public void LayoutOnlyEnablesV4StylesWhenTheSingleRolloutSwitchIsEnabled(bool? enabled)
    {
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.AddConsoleNotifications();
        context.Services.AddSingleton(new CatalogAdminOptions());
        context.Services.AddSingleton<ConsoleAgentContextRegistry>();
        context.Services.AddSingleton<IConsoleProductMode>(new ConfiguredConsoleProductMode(ConsoleProductMode.Full));
        context.Services.AddSingleton<IConsoleCapabilityManifest>(ConsoleCapabilityManifest.FromConfigurationList(null));
        context.AddAuthorization().SetNotAuthorized();
        if (enabled.HasValue)
        {
            context.Services.AddSingleton(new ConsoleV4Options { Enabled = enabled.Value });
        }

        var page = context.Render<ConsoleLayout>();

        Assert.Equal(enabled == true ? "true" : null, page.Find(".console-shell").GetAttribute("data-console-v4"));
        Assert.Single(page.FindAll("#console-main"));
        Assert.Equal("#console-main", page.Find(".console-skip-link").GetAttribute("href"));
    }

    [Theory]
    [InlineData("full")]
    [InlineData("witness")]
    public void ModesKeepFocusedNavigationWithoutPreviewBanner(string mode)
    {
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.AddConsoleNotifications();
        context.Services.AddSingleton(new CatalogAdminOptions());
        context.Services.AddSingleton<ConsoleAgentContextRegistry>();
        context.Services.AddSingleton<IConsoleProductMode>(
            new ConfiguredConsoleProductMode(ConsoleProductModeParser.Parse(mode)));
        context.Services.AddSingleton<IConsoleCapabilityManifest>(ConsoleCapabilityManifest.FromConfigurationList(null));
        context.AddAuthorization().SetAuthorized("synthetic-operator");
        context.Services.GetRequiredService<NavigationManager>().NavigateTo("/operate/scenes");
        var page = context.Render<ConsoleLayout>();
        Assert.Equal(mode, page.Find("[data-console-mode]").GetAttribute("data-console-mode"));
        Assert.NotEmpty(page.FindAll("a[href='/inbox']"));
        Assert.NotEmpty(page.FindAll("a[href='/operate/connections']"));
        Assert.Empty(page.FindAll("[data-focused-preview]"));
    }

    [Theory]
    [InlineData("/operate/resources/import")]
    [InlineData("/operate/resources/x")]
    [InlineData("/studio")]
    [InlineData("/studio/form")]
    public void SignedInRoutesShowNoPreviewBannerOrPreviewNavigationTag(string path)
    {
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.AddConsoleNotifications();
        context.Services.AddSingleton(new CatalogAdminOptions());
        context.Services.AddSingleton<ConsoleAgentContextRegistry>();
        context.Services.AddSingleton<IConsoleProductMode>(new ConfiguredConsoleProductMode(ConsoleProductMode.Full));
        context.Services.AddSingleton<IConsoleCapabilityManifest>(ConsoleCapabilityManifest.FromConfigurationList(null));
        context.AddAuthorization().SetAuthorized("synthetic-operator");
        context.Services.GetRequiredService<NavigationManager>().NavigateTo(path);

        var page = context.Render<ConsoleLayout>();

        Assert.Empty(page.FindAll("[data-focused-preview]"));
        Assert.DoesNotContain("outside the focused", page.Markup, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(page.FindAll("#console-primary small"), tag => tag.TextContent.Trim() == "Preview");
    }

    [Fact]
    public void InvalidModeIsAConfigurationError() => Assert.Throws<ArgumentException>(() => new ConsolePresentation("admin"));
}
