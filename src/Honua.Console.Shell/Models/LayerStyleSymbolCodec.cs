using System.Text.Json;
using System.Text.Json.Nodes;

namespace Honua.Console.Shell.Models;

internal static class LayerStyleSymbolCodec
{
    public static LayerSymbolStyleModel CreateDefaultSymbol(LayerGeometryKind geometryKind, string fillColor) =>
        geometryKind switch
        {
            LayerGeometryKind.Point => new LayerSymbolStyleModel
            {
                FillColor = fillColor,
                OutlineColor = "#ffffff",
                OpacityPercent = 90,
                Size = 10,
                OutlineWidth = 1.5
            },
            LayerGeometryKind.Line => new LayerSymbolStyleModel
            {
                FillColor = fillColor,
                OutlineColor = fillColor,
                OpacityPercent = 100,
                Size = 8,
                OutlineWidth = 2.5
            },
            _ => new LayerSymbolStyleModel
            {
                FillColor = fillColor,
                OutlineColor = "#1e3a8a",
                OpacityPercent = 65,
                Size = 10,
                OutlineWidth = 1.5
            }
        };

    public static LayerSymbolStyleModel ParseSymbol(JsonElement sym, LayerGeometryKind geometryKind)
    {
        var result = CreateDefaultSymbol(geometryKind, "#2563eb");
        var symType = LayerStyleColorHelper.GetStringOrNull(sym, "type");
        if (!string.IsNullOrWhiteSpace(symType) && !IsModeledSymbolType(symType))
        {
            result.UnmodeledSymbolType = symType;
        }

        ApplyColorAndDimensions(sym, geometryKind, result);
        ApplyOutline(sym, result);
        return result;
    }

    public static JsonObject MergeSymbolNode(
        JsonObject? existing,
        LayerSymbolStyleModel symbol,
        LayerGeometryKind geometryKind)
    {
        if (!string.IsNullOrEmpty(symbol.UnmodeledSymbolType)
            && existing is not null
            && MatchesSymbolType(existing, symbol.UnmodeledSymbolType))
        {
            return existing;
        }

        if (existing is not null && ReadSymbol(existing, geometryKind) == symbol)
        {
            return existing;
        }

        var targetType = SymbolTypeFor(geometryKind);
        var node = existing is not null && MatchesSymbolType(existing, targetType)
            ? existing
            : new JsonObject { ["type"] = targetType, ["style"] = DefaultStyleFor(geometryKind) };

        node["type"] = targetType;
        node["style"] ??= DefaultStyleFor(geometryKind);
        node["color"] = LayerStyleColorHelper.BuildRgbaNode(symbol.FillColor, symbol.OpacityPercent);
        ApplyGeometryFields(node, symbol, geometryKind);
        return node;
    }

    private static LayerSymbolStyleModel ReadSymbol(JsonObject symbol, LayerGeometryKind geometryKind)
    {
        using var document = JsonDocument.Parse(symbol.ToJsonString());
        return ParseSymbol(document.RootElement, geometryKind);
    }

    public static LayerGeometryKind? InferGeometryFromRenderer(JsonElement renderer)
    {
        if (renderer.TryGetProperty("symbol", out var sym) && InferGeometryFromSymbol(sym) is { } direct)
        {
            return direct;
        }

        if (renderer.TryGetProperty("defaultSymbol", out var defSym) && InferGeometryFromSymbol(defSym) is { } def)
        {
            return def;
        }

        return InferGeometryFromArray(renderer, "uniqueValueInfos")
            ?? InferGeometryFromArray(renderer, "classBreakInfos");
    }

    private static void ApplyColorAndDimensions(JsonElement sym, LayerGeometryKind kind, LayerSymbolStyleModel result)
    {
        if (sym.TryGetProperty("color", out var color))
        {
            var (hex, opacity) = LayerStyleColorHelper.ParseRgbaColor(color, result.FillColor, result.OpacityPercent);
            result.FillColor = hex;
            result.OpacityPercent = opacity;
            if (kind == LayerGeometryKind.Line)
            {
                result.OutlineColor = hex;
            }
        }

        if (LayerStyleColorHelper.GetDoubleOrNull(sym, "size") is > 0 and var size)
        {
            result.Size = size;
        }

        if (LayerStyleColorHelper.GetDoubleOrNull(sym, "width") is >= 0 and var width)
        {
            result.OutlineWidth = width;
        }
    }

    private static void ApplyOutline(JsonElement sym, LayerSymbolStyleModel result)
    {
        if (!sym.TryGetProperty("outline", out var outline) || outline.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        if (outline.TryGetProperty("color", out var outlineColor))
        {
            var (hex, _) = LayerStyleColorHelper.ParseRgbaColor(outlineColor, result.OutlineColor, 100);
            result.OutlineColor = hex;
        }

        if (LayerStyleColorHelper.GetDoubleOrNull(outline, "width") is >= 0 and var outlineWidth)
        {
            result.OutlineWidth = outlineWidth;
        }
    }

    private static void ApplyGeometryFields(JsonObject node, LayerSymbolStyleModel symbol, LayerGeometryKind kind)
    {
        var outlineWidth = Math.Clamp(symbol.OutlineWidth, 0, 24);
        if (kind == LayerGeometryKind.Line)
        {
            node["width"] = Math.Max(0.5, outlineWidth);
            node.Remove("outline");
            node.Remove("size");
            return;
        }

        if (kind == LayerGeometryKind.Point)
        {
            node["size"] = Math.Clamp(symbol.Size, 2, 64);
        }

        var outline = node["outline"] as JsonObject ?? new JsonObject { ["type"] = "esriSLS", ["style"] = "esriSLSSolid" };
        outline["type"] = "esriSLS";
        outline["style"] ??= "esriSLSSolid";
        outline["color"] = LayerStyleColorHelper.BuildRgbaNode(symbol.OutlineColor, 100);
        outline["width"] = outlineWidth;
        node["outline"] = outline;
    }

    private static LayerGeometryKind? InferGeometryFromArray(JsonElement renderer, string propertyName)
    {
        if (!renderer.TryGetProperty(propertyName, out var arr) || arr.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        foreach (var item in arr.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Object
                && item.TryGetProperty("symbol", out var sym)
                && InferGeometryFromSymbol(sym) is { } kind)
            {
                return kind;
            }
        }

        return null;
    }

    private static LayerGeometryKind? InferGeometryFromSymbol(JsonElement sym)
    {
        if (sym.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        return LayerStyleColorHelper.GetStringOrNull(sym, "type")?.ToLowerInvariant() switch
        {
            "esrisms" or "esripms" => LayerGeometryKind.Point,
            "esrisls" => LayerGeometryKind.Line,
            "esrisfs" or "esripfs" => LayerGeometryKind.Polygon,
            _ => null
        };
    }

    private static bool IsModeledSymbolType(string symType) =>
        string.Equals(symType, "esriSMS", StringComparison.OrdinalIgnoreCase)
        || string.Equals(symType, "esriSLS", StringComparison.OrdinalIgnoreCase)
        || string.Equals(symType, "esriSFS", StringComparison.OrdinalIgnoreCase);

    private static bool MatchesSymbolType(JsonObject node, string targetType) =>
        node["type"]?.GetValue<string>() is { } current
        && string.Equals(current, targetType, StringComparison.OrdinalIgnoreCase);

    private static string SymbolTypeFor(LayerGeometryKind kind) => kind switch
    {
        LayerGeometryKind.Point => "esriSMS",
        LayerGeometryKind.Line => "esriSLS",
        _ => "esriSFS"
    };

    private static string DefaultStyleFor(LayerGeometryKind kind) => kind switch
    {
        LayerGeometryKind.Point => "esriSMSCircle",
        LayerGeometryKind.Line => "esriSLSSolid",
        _ => "esriSFSSolid"
    };
}
