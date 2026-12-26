using System.Globalization;
using System.Text.Json;
using Honua.Console.Contracts;

namespace Honua.Console.Shell.Models;

// Edits declared custom metadata fields as text and sends each value as the JSON type its schema declares.
internal static class DiscoveryCustomFieldValues
{
    public const string ListType = "stringList";

    public static Dictionary<string, string> FromResponse(DiscoveryMetadataResponse? response) =>
        (response?.CustomFieldSchemas ?? []).ToDictionary(
            schema => schema.Name,
            schema => response!.CustomFields.TryGetValue(schema.Name, out var value) ? AsText(value) : string.Empty,
            StringComparer.Ordinal);

    public static string Label(DiscoveryCustomFieldSchema schema) => string.IsNullOrWhiteSpace(schema.Title) ? schema.Name : schema.Title;

    public static string? Validate(IReadOnlyDictionary<string, string> values, IReadOnlyList<DiscoveryCustomFieldSchema> schemas)
    {
        foreach (var schema in schemas)
        {
            var text = values.GetValueOrDefault(schema.Name, string.Empty).Trim();
            if (text.Length == 0)
            {
                if (schema.Required) return $"{Label(schema)} is required.";
                continue;
            }
            if (schema.Type == "number" && !decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
                return InvalidTextMessage(schema);
        }
        return null;
    }

    public static bool CanHoldInvalidText(DiscoveryCustomFieldSchema schema) => schema.Type is "number" or "date";

    public static bool IsPlainDate(string value) =>
        string.IsNullOrEmpty(value) || DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    public static string InvalidTextMessage(DiscoveryCustomFieldSchema schema) =>
        schema.Type == "date" ? $"{Label(schema)} must be a complete date." : $"{Label(schema)} must be a number.";

    // The server replaces the whole stored dictionary when customFields is sent, so an edit starts from the
    // stored values (undeclared ones included) and an unchanged field keeps its stored JSON exactly.
    public static IReadOnlyDictionary<string, JsonElement>? Edited(IReadOnlyDictionary<string, string> values, DiscoveryMetadataResponse saved)
    {
        var stored = FromResponse(saved);
        var changed = saved.CustomFieldSchemas
            .Where(schema => values.GetValueOrDefault(schema.Name, string.Empty).Trim() != stored[schema.Name].Trim())
            .ToArray();
        if (changed.Length == 0) return null;
        var edited = new Dictionary<string, JsonElement>(saved.CustomFields, StringComparer.Ordinal);
        foreach (var schema in changed)
        {
            var text = values.GetValueOrDefault(schema.Name, string.Empty).Trim();
            if (text.Length == 0) edited.Remove(schema.Name);
            else edited[schema.Name] = Typed(schema, text);
        }
        return edited;
    }

    private static JsonElement Typed(DiscoveryCustomFieldSchema schema, string text) => schema.Type switch
    {
        "number" => JsonSerializer.SerializeToElement(decimal.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture)),
        "boolean" => JsonSerializer.SerializeToElement(string.Equals(text, "true", StringComparison.OrdinalIgnoreCase)),
        ListType => JsonSerializer.SerializeToElement(text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)),
        _ => JsonSerializer.SerializeToElement(text)
    };

    private static string AsText(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString() ?? string.Empty,
        JsonValueKind.Array => string.Join('\n', value.EnumerateArray().Select(AsText)),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Null or JsonValueKind.Undefined => string.Empty,
        _ => value.GetRawText()
    };
}
