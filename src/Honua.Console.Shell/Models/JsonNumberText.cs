using System.Globalization;
using System.Text.Json;

namespace Honua.Console.Shell.Models;

// Carries a number as the text the operator or the server wrote, because a double rounds integers above 2^53.
internal static class JsonNumberText
{
    public static bool TryParse(string? text, out JsonElement number)
    {
        number = default;
        try
        {
            using var document = JsonDocument.Parse(WithLeadingZero((text ?? string.Empty).Trim()));
            number = document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return false;
        }

        return number.ValueKind == JsonValueKind.Number;
    }

    public static bool AreInOrder(JsonElement minimum, JsonElement maximum) =>
        IsExact(minimum, out var exactMinimum) && IsExact(maximum, out var exactMaximum)
            ? exactMinimum <= exactMaximum
            : minimum.GetDouble() <= maximum.GetDouble();

    private static bool IsExact(JsonElement number, out decimal value) =>
        decimal.TryParse(number.GetRawText(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    // Browsers accept ".5" in a number input and JSON does not.
    private static string WithLeadingZero(string text) =>
        text.StartsWith('.') ? $"0{text}"
        : text.StartsWith("-.", StringComparison.Ordinal) ? $"-0{text[1..]}"
        : text;
}
