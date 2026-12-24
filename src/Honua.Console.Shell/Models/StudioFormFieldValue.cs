using System.Globalization;
using System.Text.Json;

namespace Honua.Console.Shell.Models;

// The builder edits every value as text; this writes it as the JSON type the field takes.
internal static class StudioFormFieldValue
{
    // Null for text that is not a value of the field type.
    public static JsonElement? Parse(string? fieldType, string text) => StudioFormFieldTypes.ValueKindOf(fieldType) switch
    {
        StudioFormValueKind.Integer => long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var integer)
            ? JsonSerializer.SerializeToElement(integer)
            : null,
        StudioFormValueKind.Number => JsonNumberText.Parse(text),
        StudioFormValueKind.Boolean => bool.TryParse(text, out var boolean) ? JsonSerializer.SerializeToElement(boolean) : null,
        StudioFormValueKind.Uuid => Guid.TryParse(text, out _) ? JsonSerializer.SerializeToElement(text) : null,
        StudioFormValueKind.Json => ParseJson(text),
        _ => JsonSerializer.SerializeToElement(text)
    };

    public static JsonElement ParseOrText(string? fieldType, string text) =>
        Parse(fieldType, text) ?? JsonSerializer.SerializeToElement(text);

    public static bool IsValid(string? fieldType, string text) => Parse(fieldType, text) is not null;

    public static string DescribeKind(string? fieldType) => StudioFormFieldTypes.ValueKindOf(fieldType) switch
    {
        StudioFormValueKind.Integer => "a whole number",
        StudioFormValueKind.Number => "a number",
        StudioFormValueKind.Boolean => "true or false",
        StudioFormValueKind.Uuid => "a GUID",
        StudioFormValueKind.Json => "valid JSON",
        _ => "text"
    };

    // Plain words are a JSON string without its quotes; only a broken object or list is an error.
    private static JsonElement? ParseJson(string text)
    {
        try
        {
            using var document = JsonDocument.Parse(text);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return text.TrimStart().StartsWith('{') || text.TrimStart().StartsWith('[')
                ? null
                : JsonSerializer.SerializeToElement(text);
        }
    }
}
