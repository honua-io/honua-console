using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

// Shared JSON parsing and text helpers used by the individual source-content format parsers.
internal static class EsriContentImportJson
{
    internal static readonly JsonDocumentOptions DocOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    internal static bool TryParseDocument(
        string json,
        string emptyMessage,
        [NotNullWhen(true)] out JsonDocument? document,
        [NotNullWhen(false)] out EsriParseOutcome? failure)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            document = null;
            failure = EsriParseOutcome.Failure(emptyMessage);
            return false;
        }

        try
        {
            document = JsonDocument.Parse(json, DocOptions);
            failure = null;
            return true;
        }
        catch (JsonException ex)
        {
            document = null;
            failure = EsriParseOutcome.Failure($"Not valid JSON: {ex.Message}");
            return false;
        }
    }

    internal static int CountArray(JsonElement root, string property) =>
        root.TryGetProperty(property, out var element) && element.ValueKind == JsonValueKind.Array
            ? element.GetArrayLength()
            : 0;

    internal static string? ReadString(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(property, out var value)
            && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    internal static string? ReadTitle(JsonElement root, string fallbackObjectProperty = "item") =>
        ReadString(root, "title")
        ?? (root.TryGetProperty(fallbackObjectProperty, out var nested) ? ReadString(nested, "title") : null);

    internal static string CapitalizeFirst(string value) =>
        string.IsNullOrEmpty(value) ? value : char.ToUpperInvariant(value[0]) + value[1..];

    internal static string Slugify(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "imported";
        }

        var chars = value.Trim().ToLowerInvariant()
            .Select(c => char.IsLetterOrDigit(c) ? c : '-')
            .ToArray();
        var slug = new string(chars);
        while (slug.Contains("--", StringComparison.Ordinal))
        {
            slug = slug.Replace("--", "-", StringComparison.Ordinal);
        }

        return slug.Trim('-');
    }
}
