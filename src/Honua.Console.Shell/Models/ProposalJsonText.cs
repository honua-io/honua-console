using System.Text.Json;

namespace Honua.Console.Shell.Models;

internal static class ProposalJsonText
{
    public static bool StartsAsJson(string text) => text.AsSpan().TrimStart() is ['{' or '[', ..];

    // Null for anything but the text of a JSON object or array.
    public static JsonElement? TryParse(string text)
    {
        if (!StartsAsJson(text))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(text);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
