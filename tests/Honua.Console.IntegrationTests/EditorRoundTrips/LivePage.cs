using AngleSharp.Dom;
using Bunit;
using Bunit.Extensions.WaitForHelpers;
using Microsoft.AspNetCore.Components;

namespace Honua.Console.IntegrationTests.EditorRoundTrips;

internal static class LivePage
{
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    public static IElement Await(this IRenderedComponent<IComponent> page, string selector)
    {
        try
        {
            return page.WaitForElement(selector, Patience);
        }
        catch (WaitForFailedException notOffered)
        {
            throw new InvalidOperationException($"The page does not offer {selector}. It shows: {page.ShownText()}", notOffered);
        }
    }

    // A page can still be drawing when it is used. The control is found and used in one step of the renderer, so that
    // no event goes to an old drawing.
    public static void Use(this IRenderedComponent<IComponent> page, string selector, Action<IElement> use)
    {
        var deadline = DateTimeOffset.UtcNow + Patience;
        while (true)
        {
            page.Await(selector);
            try
            {
                page.InvokeAsync(() => use(page.Find(selector))).GetAwaiter().GetResult();
                return;
            }
            catch (ElementNotFoundException) when (DateTimeOffset.UtcNow < deadline)
            {
            }
        }
    }

    public static void Press(this IRenderedComponent<IComponent> page, string selector) =>
        page.Use(selector, control => control.Click());

    // An event is handled after the call that sends it returns when the page is still loading.
    public static bool Enables(this IRenderedComponent<IComponent> page, string selector)
    {
        try
        {
            page.WaitForState(() => page.IsEnabled(selector), Patience);
            return true;
        }
        catch (WaitForFailedException)
        {
            return false;
        }
    }

    public static bool IsEnabled(this IRenderedComponent<IComponent> page, string selector) =>
        page.FindAll(selector) is [var control, ..] && !control.IsDisabled();

    public static string ShownText(this IRenderedComponent<IComponent> page) =>
        string.Join(' ', page.Nodes.Select(node => node.TextContent).SelectMany(text => text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));
}
