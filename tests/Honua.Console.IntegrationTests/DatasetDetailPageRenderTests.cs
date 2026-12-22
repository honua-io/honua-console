using Bunit;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed class DatasetDetailPageRenderTests
{
    [Fact]
    public void Detail_ValidationDependenciesAndMountedTabsRemainAvailable()
    {
        var (context, registry) = CreateContext(new ConsoleV4Options { Enabled = true });
        using var ctx = context;
        var page = ctx.Render<OperateResourceDetailPage>(p => p.Add(x => x.ResourceId, "parcels"));
        page.WaitForAssertion(() => Assert.Equal("parcels", page.Find("h1").TextContent));
        Assert.Single(page.FindAll(".console-page-heading-v4"));
        Assert.Equal("/console/operate/resources/parcels#fields", page.Find("nav a").GetAttribute("href"));
        Assert.Contains("Check field values", page.Markup);
        Assert.Contains("Public parcels", page.Markup);
        Assert.Equal("parcels", Assert.Single(registry.Current.Entities).ResourceId);
        CatalogAdminPreview.Capture("data-dataset-detail", page.Markup);
        page.Render(p => p.Add(x => x.ResourceId, "missing"));
        page.WaitForAssertion(() => Assert.Contains("Dataset not found", page.Markup, StringComparison.OrdinalIgnoreCase));
        Assert.Empty(registry.Current.Selection);
        CatalogAdminPreview.Capture("data-dataset-missing", page.Markup);
    }

    private static (BunitContext Context, ConsoleAgentContextRegistry Registry) CreateContext(ConsoleV4Options options)
    {
        var ctx = new BunitContext();
        ctx.AddConsoleNotifications();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        var registry = new ConsoleAgentContextRegistry();
        ctx.Services.AddSingleton(registry);
        ctx.Services.AddSingleton(options);
        ctx.Services.AddSingleton<NavigationManager>(new MountedNavigationManager("/console/", "operate/data"));
        ctx.Services.AddSingleton<IOperateTransitionDataSource>(new DatasetDataSource());
        return (ctx, registry);
    }

}
