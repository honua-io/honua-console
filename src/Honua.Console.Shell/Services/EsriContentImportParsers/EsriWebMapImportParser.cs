using System.Text.Json;
using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

// Parses source Web Map JSON documents into Honua map-package mapping previews without contacting a server.
public sealed class EsriWebMapImportParser
{
    public EsriParseOutcome Parse(string json, string? fileName = null)
    {
        using var parsed = EsriContentImportJson.ParseDocument(
            json,
            "Paste or upload Web Map JSON to see the layer mapping.");
        if (parsed.Failure is { } failure)
        {
            return failure;
        }

        var root = parsed.Document!.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            return EsriParseOutcome.Failure("Web Map JSON must be a JSON object with an operationalLayers array.");
        }

        return BuildOutcome(root, fileName);
    }

    private static EsriParseOutcome BuildOutcome(JsonElement root, string? fileName)
    {
        var rows = new List<EsriMappingRow>();
        var operationalCount = MapOperationalLayers(root, rows);
        if (rows.Count == 0)
        {
            return EsriParseOutcome.Failure("No operationalLayers found in the Web Map JSON.");
        }

        var popupCount = rows.Count(r => r.Note.Contains("popup", StringComparison.OrdinalIgnoreCase));
        var stats = new WebMapStats
        {
            OperationalCount = operationalCount,
            BasemapCount = CountBasemapLayers(root),
            BookmarkCount = EsriContentImportJson.CountArray(root, "bookmarks"),
            WidgetCount = MapWidgets(root, rows),
            HasPopups = popupCount > 0,
            HasInitialExtent = root.TryGetProperty("initialState", out _) || root.TryGetProperty("mapRangeInfo", out _),
        };

        var title = EsriContentImportJson.ReadTitle(root);
        var result = new EsriConversionResult(
            EsriContentKind.WebMap,
            "Source Web Map JSON",
            fileName ?? "web-map.json",
            "honua.map-package.v1",
            EsriContentImportJson.Slugify(title ?? "imported-web-map"),
            BuildSummary(stats),
            rows,
            BuildCarryOver(stats));

        return EsriParseOutcome.Success(result);
    }

    private sealed class WebMapStats
    {
        public int OperationalCount { get; init; }
        public int BasemapCount { get; init; }
        public int BookmarkCount { get; init; }
        public int WidgetCount { get; init; }
        public bool HasPopups { get; init; }
        public bool HasInitialExtent { get; init; }
    }

    private static int MapOperationalLayers(JsonElement root, List<EsriMappingRow> rows)
    {
        if (!root.TryGetProperty("operationalLayers", out var layers) || layers.ValueKind != JsonValueKind.Array)
        {
            return 0;
        }

        var count = 0;
        foreach (var layer in layers.EnumerateArray())
        {
            count++;
            rows.Add(MapWebMapLayer(layer));
        }

        return count;
    }

    // baseMap layers convert as referenced basemap/tile layers.
    private static int CountBasemapLayers(JsonElement root) =>
        root.TryGetProperty("baseMap", out var baseMap)
        && baseMap.ValueKind == JsonValueKind.Object
        && baseMap.TryGetProperty("baseMapLayers", out var baseLayers)
        && baseLayers.ValueKind == JsonValueKind.Array
            ? baseLayers.GetArrayLength()
            : 0;

    // Widgets in a Web Map are dropped (re-add in Studio) — count and surface them as drop rows.
    private static int MapWidgets(JsonElement root, List<EsriMappingRow> rows)
    {
        if (!root.TryGetProperty("widgets", out var widgets) || widgets.ValueKind != JsonValueKind.Array)
        {
            return 0;
        }

        var count = 0;
        foreach (var widget in widgets.EnumerateArray())
        {
            count++;
            var name = EsriContentImportJson.ReadString(widget, "title")
                ?? EsriContentImportJson.ReadString(widget, "type")
                ?? "Widget";
            rows.Add(new EsriMappingRow(
                name,
                "Widget",
                null,
                ImportFidelity.Drop,
                "widget · re-add in Studio after import",
                Included: false));
        }

        return count;
    }

    private static List<EsriCarryOver> BuildCarryOver(WebMapStats stats)
    {
        var carryOver = new List<EsriCarryOver>
        {
            new("basemap", stats.BasemapCount > 0),
            new($"{stats.BookmarkCount} bookmarks", stats.BookmarkCount > 0),
            new("popups → templates", stats.HasPopups),
            new("initial extent", stats.HasInitialExtent),
        };
        if (stats.WidgetCount > 0)
        {
            carryOver.Add(new EsriCarryOver($"{stats.WidgetCount} widgets dropped", false));
        }

        return carryOver;
    }

    private static List<string> BuildSummary(WebMapStats stats)
    {
        var summary = new List<string> { $"{stats.OperationalCount} operational layers" };
        if (stats.BasemapCount > 0)
        {
            summary.Add($"{stats.BasemapCount} basemap");
        }
        if (stats.BookmarkCount > 0)
        {
            summary.Add($"{stats.BookmarkCount} bookmarks");
        }
        if (stats.WidgetCount > 0)
        {
            summary.Add($"{stats.WidgetCount} unsupported widgets");
        }

        return summary;
    }

    private sealed class WebMapLayerInfo
    {
        public required string Name { get; init; }
        public required string LayerType { get; init; }
        public string? RendererType { get; init; }
        public required string NormalizedType { get; init; }
        public required string TargetLayer { get; init; }
    }

    private static EsriMappingRow MapWebMapLayer(JsonElement layer)
    {
        var name = EsriContentImportJson.ReadString(layer, "title")
            ?? EsriContentImportJson.ReadString(layer, "id")
            ?? "Layer";
        var layerType = EsriContentImportJson.ReadString(layer, "layerType")
            ?? EsriContentImportJson.ReadString(layer, "type")
            ?? "Layer";
        var info = new WebMapLayerInfo
        {
            Name = name,
            LayerType = layerType,
            RendererType = ReadRendererType(layer),
            NormalizedType = NormalizeLayerType(layerType),
            TargetLayer = ToHonuaLayer(name, layerType),
        };

        return ClassifyWebMapLayer(layer, info);
    }

    private static EsriMappingRow ClassifyWebMapLayer(JsonElement layer, WebMapLayerInfo info)
    {
        // Heatmap renderers are not representable in map-package.v1 -> drop.
        if (string.Equals(info.RendererType, "heatmap", StringComparison.OrdinalIgnoreCase)
            || info.Name.Contains("heatmap", StringComparison.OrdinalIgnoreCase))
        {
            return new EsriMappingRow(info.Name, $"{info.NormalizedType} · Heatmap", null, ImportFidelity.Drop, "heatmap renderer not in map-package.v1", Included: false);
        }

        if (IsRemoteTileLayer(info.LayerType))
        {
            return new EsriMappingRow(info.Name, info.NormalizedType, info.TargetLayer, ImportFidelity.Clean, "referenced", BoundResource: "remote tiles");
        }

        // No resolvable source -> needs a manual data-resource binding (Charter section 11).
        if (!HasResolvableSource(layer))
        {
            return new EsriMappingRow(info.Name, info.NormalizedType, info.TargetLayer, ImportFidelity.Manual, "pick a resource or import data first");
        }

        // Expression labels / unique-value renderers degrade to static styling.
        if (string.Equals(info.RendererType, "uniqueValue", StringComparison.OrdinalIgnoreCase) || HasArcadeLabel(layer))
        {
            return new EsriMappingRow(info.Name, $"{info.NormalizedType} · UniqueValue", info.TargetLayer, ImportFidelity.Degrade, "Arcade label expr → static label", BoundResource: EsriContentImportJson.Slugify(info.Name));
        }

        var note = layer.TryGetProperty("popupInfo", out _) ? "popup → template" : "matched by URL";
        return new EsriMappingRow(info.Name, info.NormalizedType, info.TargetLayer, ImportFidelity.Clean, note, BoundResource: EsriContentImportJson.Slugify(info.Name));
    }

    // Tile / imagery layers convert clean as referenced basemap layers.
    private static bool IsRemoteTileLayer(string layerType) =>
        layerType.Contains("Tile", StringComparison.OrdinalIgnoreCase)
        || layerType.Contains("Imagery", StringComparison.OrdinalIgnoreCase)
        || layerType.Contains("Vector", StringComparison.OrdinalIgnoreCase);

    private static bool HasResolvableSource(JsonElement layer) =>
        !string.IsNullOrWhiteSpace(EsriContentImportJson.ReadString(layer, "url"))
        || !string.IsNullOrWhiteSpace(EsriContentImportJson.ReadString(layer, "itemId"))
        || !string.IsNullOrWhiteSpace(EsriContentImportJson.ReadString(layer, "styleUrl"));

    private static string? ReadRendererType(JsonElement layer)
    {
        if (layer.TryGetProperty("layerDefinition", out var def)
            && def.TryGetProperty("drawingInfo", out var drawingInfo)
            && drawingInfo.TryGetProperty("renderer", out var renderer))
        {
            return EsriContentImportJson.ReadString(renderer, "type");
        }

        if (layer.TryGetProperty("renderer", out var direct))
        {
            return EsriContentImportJson.ReadString(direct, "type");
        }

        return null;
    }

    private static bool HasArcadeLabel(JsonElement layer)
    {
        if (!layer.TryGetProperty("layerDefinition", out var def)
            || !def.TryGetProperty("drawingInfo", out var drawingInfo)
            || !drawingInfo.TryGetProperty("labelingInfo", out var labeling)
            || labeling.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        foreach (var label in labeling.EnumerateArray())
        {
            if (label.TryGetProperty("labelExpressionInfo", out var expr)
                && expr.TryGetProperty("expression", out _))
            {
                return true;
            }
        }

        return false;
    }

    private static string NormalizeLayerType(string layerType) =>
        layerType.Replace("ArcGISFeatureLayer", "FeatureLayer", StringComparison.Ordinal)
            .Replace("ArcGISTiledMapServiceLayer", "TileLayer", StringComparison.Ordinal)
            .Replace("ArcGISImageServiceLayer", "ImageryLayer", StringComparison.Ordinal)
            .Replace("VectorTileLayer", "VectorTileLayer", StringComparison.Ordinal);

    private static string ToHonuaLayer(string name, string layerType)
    {
        var slug = EsriContentImportJson.Slugify(name);
        if (layerType.Contains("Tile", StringComparison.OrdinalIgnoreCase) || layerType.Contains("Imagery", StringComparison.OrdinalIgnoreCase))
        {
            return $"basemap/{slug}";
        }

        // Geometry guess: lines for road-like names, points for hydrant/well-like, else fill.
        if (name.Contains("road", StringComparison.OrdinalIgnoreCase) || name.Contains("street", StringComparison.OrdinalIgnoreCase)
            || name.Contains("rail", StringComparison.OrdinalIgnoreCase))
        {
            return $"{slug}/line";
        }

        if (name.Contains("hydrant", StringComparison.OrdinalIgnoreCase) || name.Contains("well", StringComparison.OrdinalIgnoreCase)
            || name.Contains("station", StringComparison.OrdinalIgnoreCase) || name.Contains("point", StringComparison.OrdinalIgnoreCase))
        {
            return $"{slug}/circle";
        }

        return $"{slug}/fill";
    }
}
