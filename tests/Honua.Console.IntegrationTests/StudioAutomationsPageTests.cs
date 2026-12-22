using Bunit;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed class StudioAutomationsPageTests
{
    [Fact]
    public void UnboundRuntime_RendersMissingBindingState_NotEmpty()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton<ICollectAutomationClient>(new UnsupportedCollectAutomationClient());

        var page = ctx.Render<StudioAutomationsPage>();

        page.WaitForAssertion(
            () => Assert.NotEmpty(page.FindAll("section.console-state-error")),
            TimeSpan.FromSeconds(5));
        Assert.Contains("Automation authoring is not bound", page.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("No automations yet", page.Markup, StringComparison.Ordinal);
        Assert.True(page.Find("section.automation-page").ClassList.Contains("console-automations-v4"));
        Assert.Single(page.FindAll("section > link[rel='stylesheet'][href$='studio-automations-v4.css']"));
        Assert.Single(page.FindAll(".console-page-heading-v4"));
        Assert.Single(page.FindAll("h1"));
        CatalogAdminPreview.Capture("automations-unbound", $"<div class=\"console-shell\" data-console-v4=\"true\">{page.Markup}</div>");
    }

    [Fact]
    public async Task BoundRuntime_ListsSeededAutomationWithRuleCountAndVersion()
    {
        var registry = new ConsoleAgentContextRegistry();
        using var ctx = new BunitContext();
        ctx.Services.AddSingleton(registry);
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        ctx.Services.AddSingleton<ICollectAutomationClient>(InMemoryCollectAutomationClient.CreateSeeded());

        ctx.Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>().NavigateTo("/studio/automations?secret=private");

        var page = ctx.Render<StudioAutomationsPage>();

        page.WaitForAssertion(
            () => Assert.NotEmpty(page.FindAll("tbody th a")),
            TimeSpan.FromSeconds(5));
        Assert.Contains("Permit intake automation", page.Markup, StringComparison.Ordinal);
        Assert.Contains("New automation", page.Markup, StringComparison.Ordinal);

        var automationLink = page.FindAll("tbody th a")
            .Single(link => link.TextContent.Contains("Permit intake automation", StringComparison.Ordinal));
        Assert.StartsWith("/studio/automations/", automationLink.GetAttribute("href"), StringComparison.Ordinal);
        Assert.True(page.Find("section.automation-page").ClassList.Contains("console-automations-v4"));
        Assert.Equal("/studio/automations/new", page.Find(".automation-list-actions a").GetAttribute("href"));

        var row = automationLink.Closest("tr")!;
        var cells = row.QuerySelectorAll("td");
        Assert.Equal("Enabled", cells[0].TextContent.Trim());
        Assert.Equal("v1", cells[2].TextContent.Trim());
        Assert.True(int.Parse(cells[1].TextContent.Trim(), System.Globalization.CultureInfo.InvariantCulture) > 0);
        Assert.NotNull(cells[3].QuerySelector("time[datetime]"));
        Assert.Single(page.FindAll("h1"));
        Assert.Single(page.FindAll(".console-page-heading-v4"));
        CatalogAdminPreview.Capture("automations-seeded", $"<div class=\"console-shell\" data-console-v4=\"true\">{page.Markup}</div>");
        Assert.Equal("/studio/automations", registry.Current.Route);
        Assert.Empty(registry.Current.Entities);
        await ctx.DisposeComponentsAsync();
        Assert.Empty(registry.Current.Filters);
        Assert.Equal(0, registry.Current.Unsaved.ChangedFieldCount);
    }
}
