using Bunit;
using Honua.Console.Shell.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed class StudioReportBuilderRenderTests
{
    [Fact]
    public void ReportRoute_RendersRetirementNoticeAndLinksToConsoleCapabilities()
    {
        using var ctx = new BunitContext();
        ctx.Services.GetRequiredService<NavigationManager>().NavigateTo("/studio/report");

        var page = ctx.Render<StudioReportBuilderPage>();

        Assert.NotNull(page.Find("[data-report-builder-retired]"));
        Assert.Contains("Report builder has been retired", page.Markup, StringComparison.Ordinal);
        Assert.Contains("/catalog", page.Markup, StringComparison.Ordinal);
        Assert.Contains("/operate/publishing", page.Markup, StringComparison.Ordinal);
        Assert.Contains("/studio", page.Markup, StringComparison.Ordinal);
        Assert.Contains("/studio/styles", page.Markup, StringComparison.Ordinal);
        Assert.Contains("/studio/form", page.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("data-report-builder=", page.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("data-report-publication", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void StudioReportBuilderPage_DeclaresReportRoute()
    {
        var templates = typeof(StudioReportBuilderPage)
            .GetCustomAttributes(typeof(RouteAttribute), inherit: false)
            .Cast<RouteAttribute>()
            .Select(attribute => attribute.Template)
            .ToArray();

        Assert.Equal(["/studio/report"], templates);
    }
}
