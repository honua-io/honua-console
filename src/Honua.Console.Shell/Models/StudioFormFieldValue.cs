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
        _ => JsonSerializer.SerializeToElement(text)
    };

    public static JsonElement ParseOrText(string? fieldType, string text) =>
        Parse(fieldType, text) ?? JsonSerializer.SerializeToElement(text);

    public static bool IsValid(string? fieldType, string text) => Parse(fieldType, text) is not null;

    public static bool IsDynamicToken(string text) => text.TrimStart().StartsWith('@');

    public static string DescribeKind(string? fieldType) => StudioFormFieldTypes.ValueKindOf(fieldType) switch
    {
        StudioFormValueKind.Integer => "a whole number",
        StudioFormValueKind.Number => "a number",
        StudioFormValueKind.Boolean => "true or false",
        _ => "text"
    };
}
