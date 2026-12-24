using AngleSharp.Dom;
using Bunit;
using Honua.Console.Shell.DependencyInjection;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

// The shipping Console registers its services without a support address.
public sealed class SupportNotAvailableTests
{
    [Fact]
    public void SupportPageOffersNoFormAndPointsToTheDocumentation()
    {
        using var context = ShippingContext();

        var page = context.Render<SupportPage>();

        Assert.Empty(page.FindAll("textarea, input, select, button"));
        AssertSaysSoAndPointsToTheDocumentation(page.Find("section"));
    }

    [Fact]
    public void TicketPageSaysSoInsteadOfLoadingATicket()
    {
        using var context = ShippingContext();

        var page = context.Render<SupportTicketDetailPage>(parameters => parameters.Add(component => component.TicketId, "ticket-9"));

        Assert.DoesNotContain("Track the diagnosis", page.Markup, StringComparison.Ordinal);
        AssertSaysSoAndPointsToTheDocumentation(page.Find("section"));
    }

    private static void AssertSaysSoAndPointsToTheDocumentation(IElement page)
    {
        Assert.Contains("Support tickets are not available", page.TextContent, StringComparison.Ordinal);
        Assert.Equal(ConsoleDocumentation.Home, page.QuerySelector("[data-support-documentation] a")!.GetAttribute("href"));
        Assert.DoesNotContain("base URL", page.TextContent, StringComparison.OrdinalIgnoreCase);
    }

    private static BunitContext ShippingContext()
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddHonuaConsoleShell(new HonuaConsoleShellOptions { ServerBaseUrl = "https://fixture.invalid/" });
        context.Services.GetRequiredService<NavigationManager>().NavigateTo("/support");
        return context;
    }
}
