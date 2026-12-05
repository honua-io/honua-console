using Microsoft.JSInterop;

namespace Honua.Console.Shell.Services;

// Copies text through the browser clipboard. False when the browser refused or interop is unavailable
// (prerender, bUnit, a torn-down circuit), so callers only report "Copied" after a real copy.
public static class ConsoleClipboard
{
    public const string ModulePath = "./_content/Honua.Console.Shell/catalog-item-editor.js";

    public static async Task<bool> CopyAsync(IJSRuntime js, string text)
    {
        try
        {
            await using var clipboard = await js.InvokeAsync<IJSObjectReference>("import", ModulePath);
            return await clipboard.InvokeAsync<bool>("copyText", text);
        }
        catch (Exception exception) when (exception is JSException or JSDisconnectedException or InvalidOperationException or TaskCanceledException)
        {
            return false;
        }
    }
}
