using Bunit;
using Honua.Console.Shell.Pages;

namespace Honua.Console.IntegrationTests;

public sealed class PublishedMapPageRenderTests
{
    [Fact]
    public void ValidRoute_RendersRetirementNoticeWithoutStudioBundle()
    {
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Strict;

        var page = context.Render<PublishedMapPage>(p => p.Add(c => c.Route, "maps/parcels"));

        Assert.Contains("Studio published map viewer has been retired", page.Markup, StringComparison.Ordinal);
        Assert.Contains("ADR-0003", page.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("_studio/", page.Markup, StringComparison.Ordinal);
        Assert.Empty(context.JSInterop.Invocations);
    }

    [Theory]
    [InlineData("maps/%25252e%25252e")]
    [InlineData("maps/%2e%2e/admin")]
    [InlineData("")]
    [InlineData("maps/../admin")]
    [InlineData("maps/%2fadmin")]
    [InlineData("maps//parcels")]
    public void InvalidRoute_ShowsMissingState(string route)
    {
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Strict;

        var page = context.Render<PublishedMapPage>(p => p.Add(c => c.Route, route));

        Assert.Contains("Published map not found", page.Markup, StringComparison.Ordinal);
        Assert.Empty(context.JSInterop.Invocations);
    }
}
