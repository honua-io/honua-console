using AngleSharp.Dom;
using Bunit;
using Bunit.Extensions.WaitForHelpers;
using Bunit.Rendering;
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
        catch (WaitForFailedException)
        {
            throw new InvalidOperationException($"The page does not offer {selector}. It shows: {page.ShownText()}");
        }
    }

    // A page can still be drawing when it is used; an event sent to an old drawing is tried again.
    public static void Use(this IRenderedComponent<IComponent> page, Action action)
    {
        var deadline = DateTimeOffset.UtcNow + Patience;
        while (true)
        {
            try
            {
                action();
                return;
            }
            catch (UnknownEventHandlerIdException) when (DateTimeOffset.UtcNow < deadline)
            {
                Thread.Sleep(50);
            }
        }
    }

    public static void Press(this IRenderedComponent<IComponent> page, string selector) =>
        page.Use(() => page.Await(selector).Click());

    // An event is handled after the call that sends it returns when the page is still loading.
    public static bool Enables(this IRenderedComponent<IComponent> page, string selector)
    {
        try
        {
            page.WaitForState(() => page.IsEnabled(selector), TimeSpan.FromSeconds(10));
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
