using System.Text.Json;
using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

// Parses source narrative-map exports into Honua report mapping previews.
public sealed class EsriStoryMapImportParser
{
    public EsriParseOutcome Parse(string json, string? sourceLabel = null)
    {
        if (!EsriContentImportJson.TryParseDocument(
            json,
            "Paste an export, or enter a StoryMap URL / item ID to see the section mapping.",
            out var doc,
            out var failure))
        {
            return failure;
        }

        using (doc)
        {
            var root = doc.RootElement;
            var rows = new List<EsriMappingRow>();
            MapStoryNodes(root, rows);

            if (rows.Count == 0)
            {
                return EsriParseOutcome.Failure("No story nodes/sections found in the StoryMap export.");
            }

            var title = EsriContentImportJson.ReadTitle(root, fallbackObjectProperty: "config");
            var result = new EsriConversionResult(
                EsriContentKind.StoryMap,
                "Source story map",
                sourceLabel ?? "storymap-export.json",
                "honua.report.v1",
                EsriContentImportJson.Slugify(title ?? "imported-storymap"),
                BuildSummary(rows),
                rows,
                []);

            return EsriParseOutcome.Success(result);
        }
    }

    // StoryMaps express nodes as a "nodes" map keyed by id; also accept a flat "sections" array.
    private static void MapStoryNodes(JsonElement root, List<EsriMappingRow> rows)
    {
        if (root.TryGetProperty("nodes", out var nodes) && nodes.ValueKind == JsonValueKind.Object)
        {
            foreach (var node in nodes.EnumerateObject())
            {
                rows.Add(MapStoryMapBlock(node.Value));
            }
        }
        else if (root.TryGetProperty("sections", out var sections) && sections.ValueKind == JsonValueKind.Array)
        {
            foreach (var section in sections.EnumerateArray())
            {
                rows.Add(MapStoryMapBlock(section));
            }
        }
    }

    private static List<string> BuildSummary(IReadOnlyList<EsriMappingRow> rows)
    {
        var summary = new List<string> { $"{rows.Count} sections" };
        var mapCount = rows.Count(r => r.SourceType.Contains("map", StringComparison.OrdinalIgnoreCase));
        if (mapCount > 0)
        {
            summary.Add($"{mapCount} embedded maps");
        }

        var dropped = rows.Count(r => r.Fidelity == ImportFidelity.Drop);
        if (dropped > 0)
        {
            summary.Add($"{dropped} external embeds");
        }

        return summary;
    }

    private static EsriMappingRow MapStoryMapBlock(JsonElement node)
    {
        var type = EsriContentImportJson.ReadString(node, "type")
            ?? EsriContentImportJson.ReadString(node, "block")
            ?? "text";
        var name = EsriContentImportJson.ReadString(node, "title")
            ?? EsriContentImportJson.ReadString(node, "name")
            ?? EsriContentImportJson.CapitalizeFirst(type);

        return type.ToLowerInvariant() switch
        {
            "cover" or "storycover" => new EsriMappingRow(name, "cover", "report hero", ImportFidelity.Clean, "title + image"),
            "text" or "paragraph" => new EsriMappingRow(name, "text", "markdown", ImportFidelity.Clean, "—"),
            "map" or "webmap" or "expressmap" => new EsriMappingRow(name, "map", "embedded map", ImportFidelity.Clean, "→ map"),
            "sidecar" or "immersive" => new EsriMappingRow(name, "sidecar", "scroll section", ImportFidelity.Degrade, "scroll-driven → stepped sections"),
            "swipe" => new EsriMappingRow(name, "swipe", "side-by-side maps", ImportFidelity.Degrade, "swipe → static comparison"),
            "gallery" or "imagegallery" => new EsriMappingRow(name, "gallery", "image grid", ImportFidelity.Clean, "image grid"),
            "embed" or "video" or "embedexternal" => new EsriMappingRow(name, "embed (external)", null, ImportFidelity.Drop, "external embed blocked · keep link", Included: false),
            "image" => new EsriMappingRow(name, "image", "image block", ImportFidelity.Clean, "—"),
            _ => new EsriMappingRow(name, type, "markdown", ImportFidelity.Degrade, $"{type} → markdown approximation"),
        };
    }
}
