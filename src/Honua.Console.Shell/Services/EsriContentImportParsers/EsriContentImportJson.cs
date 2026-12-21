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

    internal sealed class ParsedDocument : IDisposable
    {
        public JsonDocument? Document { get; init; }
        public EsriParseOutcome? Failure { get; init; }

        public void Dispose() => Document?.Dispose();
    }

    internal static ParsedDocument ParseDocument(string json, string emptyMessage)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new ParsedDocument { Failure = EsriParseOutcome.Failure(emptyMessage) };
        }

        try
        {
            return new ParsedDocument { Document = JsonDocument.Parse(json, DocOptions) };
        }
        catch (JsonException ex)
        {
            return new ParsedDocument { Failure = EsriParseOutcome.Failure($"Not valid JSON: {ex.Message}") };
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
