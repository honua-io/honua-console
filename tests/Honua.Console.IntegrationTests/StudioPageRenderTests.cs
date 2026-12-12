using Bunit;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed class StudioPageRenderTests
{
    [Fact]
    public void StudioRoute_RendersRetirementNoticeAndLinksToConsoleCapabilities()
    {
        using var ctx = new BunitContext();
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        ctx.Services.GetRequiredService<NavigationManager>().NavigateTo("/studio");

        var cut = ctx.Render<StudioPage>();

        Assert.NotNull(cut.Find("[data-studio-retired]"));
        Assert.Contains("Studio has been retired", cut.Markup, StringComparison.Ordinal);
        Assert.Contains("ADR-0003", cut.Markup, StringComparison.Ordinal);
        Assert.Contains("Honua SDK Skills", cut.Markup, StringComparison.Ordinal);
        Assert.Contains("/catalog", cut.Markup, StringComparison.Ordinal);
        Assert.Contains("/operate/publishing", cut.Markup, StringComparison.Ordinal);
        Assert.Contains("/studio/styles", cut.Markup, StringComparison.Ordinal);
        Assert.Contains("/studio/form", cut.Markup, StringComparison.Ordinal);
        Assert.Contains("/operate/geoprocessing", cut.Markup, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("drafts")]
    [InlineData("processes")]
    [InlineData("proof")]
    [InlineData("apps/map-1/preview")]
    [InlineData("map")]
    [InlineData("dashboard")]
    [InlineData("analysis")]
    public void RetiredSubpaths_RenderCatchAllRetirementNotice(string subpath)
    {
        using var ctx = new BunitContext();
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = false });
        ctx.Services.GetRequiredService<NavigationManager>().NavigateTo($"/studio/{subpath}");

        var cut = ctx.Render<StudioPage>(p => p.Add(c => c.Path, subpath));

        Assert.NotNull(cut.Find("[data-studio-retired]"));
        Assert.Contains("Studio has been retired", cut.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("data-studio-mount", cut.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void StudioPage_DeclaresRootAndCatchAllRoutes()
    {
        var templates = typeof(StudioPage)
            .GetCustomAttributes(typeof(RouteAttribute), inherit: false)
            .Cast<RouteAttribute>()
            .Select(attribute => attribute.Template)
            .ToArray();

        Assert.Contains("/studio", templates);
        Assert.Contains("/studio/{*Path}", templates);
    }
}
