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

    [Fact]
    public void Detail_ReportsUnqueriedDependentsAsNotReportedInsteadOfNone()
    {
        var (context, _) = CreateContext(new ConsoleV4Options { Enabled = true });
        using var ctx = context;
        ctx.Services.AddSingleton<IOperateTransitionDataSource>(new UnreportedDependentsDataSource());
        var page = ctx.Render<OperateResourceDetailPage>(p => p.Add(x => x.ResourceId, "parcels"));
        page.WaitForAssertion(() => Assert.Equal("parcels", page.Find("h1").TextContent));

        var values = page.FindAll("dl dd").Select(dd => dd.TextContent.Trim()).ToArray();
        Assert.Equal("Not reported", values[3]);
        Assert.Equal("Not reported", values[4]);
        Assert.Equal("Not reported", values[5]);
    }

    private sealed class UnreportedDependentsDataSource : IOperateTransitionDataSource
    {
        private readonly OperateTransitionWorkspace _workspace = new(
            [],
            [
                new OperateResourceEditPreview(
                    "parcels", "parcels", "managed / public.parcels", "Published.", "Published",
                    new OperateBlastRadius([], ["Public parcels"], ["parcels"], [], [], []) { DependentsReported = false },
                    [], ["Overview"])
            ],
            [], [], []);

        public Task<OperateTransitionWorkspace> GetWorkspaceAsync(CancellationToken cancellationToken = default) => Task.FromResult(_workspace);
        public Task<OperateConnectionSummary?> FindConnectionAsync(string connectionId, CancellationToken cancellationToken = default) => Task.FromResult<OperateConnectionSummary?>(null);
        public Task<OperateResourceEditPreview?> FindResourceEditAsync(string resourceId, CancellationToken cancellationToken = default) => Task.FromResult(_workspace.ResourceEdits.FirstOrDefault(x => x.ResourceId == resourceId));
        public Task<OperateServiceDetail?> FindServiceAsync(string serviceName, CancellationToken cancellationToken = default) => Task.FromResult<OperateServiceDetail?>(null);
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
