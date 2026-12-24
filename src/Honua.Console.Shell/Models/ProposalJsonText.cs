using System.Text.Json;

namespace Honua.Console.Shell.Models;

internal static class ProposalJsonText
{
    // Null for anything but the text of a JSON object or array.
    public static JsonElement? TryParse(string text)
    {
        var start = text.AsSpan().TrimStart();
        if (start.IsEmpty || start[0] is not ('{' or '['))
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
