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
        if (geometryKind != LayerGeometryKind.Line)
        {
            ApplyOutline(sym, result);
        }

        return result;
    }

    // A symbol that the drawing leaves out is shown with these values. It stays out until one of them is changed.
    public static LayerSymbolStyleModel CreateSymbolForMissing(LayerGeometryKind geometryKind) =>
        CreateDefaultSymbol(geometryKind, LayerStyleColorHelper.PaletteColor(0));

    public static void MergeStoredSymbol(JsonObject owner, LayerSymbolStyleModel symbol, LayerGeometryKind geometryKind)
    {
        if (owner["symbol"] is JsonObject || symbol != CreateSymbolForMissing(geometryKind))
        {
            owner["symbol"] = MergeSymbolNode(owner["symbol"] as JsonObject, symbol, geometryKind);
        }
    }

    public static JsonObject MergeSymbolNode(
        JsonObject? existing,
        LayerSymbolStyleModel symbol,
        LayerGeometryKind geometryKind)
    {
        if (existing is not null && (symbol.UnmodeledSymbolType is not null || ReadSymbol(existing, geometryKind) == symbol))
        {
            return existing;
        }

        var targetType = SymbolTypeFor(geometryKind);
        if (existing is null || (existing.ContainsKey("type") && !MatchesSymbolType(existing, targetType)))
        {
            return BuildSymbolNode(targetType, symbol, geometryKind);
        }

        ApplyChanges(existing, symbol, geometryKind);
        return existing;
    }

    private static JsonObject BuildSymbolNode(string type, LayerSymbolStyleModel symbol, LayerGeometryKind geometryKind)
    {
        var node = new JsonObject
        {
            ["type"] = type,
            ["style"] = DefaultStyleFor(geometryKind),
            ["color"] = LayerStyleColorHelper.BuildRgbaNode(symbol.FillColor, symbol.OpacityPercent)
        };
        if (geometryKind == LayerGeometryKind.Line)
        {
            node["width"] = LineWidth(symbol);
            return node;
        }

        if (geometryKind == LayerGeometryKind.Point)
        {
            node["size"] = MarkerSize(symbol);
        }

        node["outline"] = BuildOutlineNode(symbol);
        return node;
    }

    private static void ApplyChanges(JsonObject node, LayerSymbolStyleModel symbol, LayerGeometryKind geometryKind)
    {
        var shown = ReadSymbol(node, geometryKind);
        if (symbol.FillColor != shown.FillColor)
        {
            node["color"] = LayerStyleColorHelper.WithHex(node["color"], symbol.FillColor, shown.OpacityPercent);
        }

        if (symbol.OpacityPercent != shown.OpacityPercent)
        {
            node["color"] = LayerStyleColorHelper.WithOpacity(node["color"], symbol.FillColor, symbol.OpacityPercent);
        }

        if (geometryKind == LayerGeometryKind.Line)
        {
            if (symbol.OutlineWidth != shown.OutlineWidth) node["width"] = LineWidth(symbol);
            return;
        }

        if (geometryKind == LayerGeometryKind.Point && symbol.Size != shown.Size)
        {
            node["size"] = MarkerSize(symbol);
        }

        ApplyOutlineChanges(node, symbol, shown);
    }

    private static void ApplyOutlineChanges(JsonObject node, LayerSymbolStyleModel symbol, LayerSymbolStyleModel shown)
    {
        var colorChanged = symbol.OutlineColor != shown.OutlineColor;
        var widthChanged = symbol.OutlineWidth != shown.OutlineWidth;
        if (node["outline"] is not JsonObject outline)
        {
            if (colorChanged || widthChanged) node["outline"] = BuildOutlineNode(symbol);
            return;
        }

        if (colorChanged) outline["color"] = LayerStyleColorHelper.WithHex(outline["color"], symbol.OutlineColor, 100);
        if (widthChanged) outline["width"] = OutlineWidth(symbol);
    }

    private static JsonObject BuildOutlineNode(LayerSymbolStyleModel symbol) => new()
    {
        ["type"] = "esriSLS",
        ["style"] = "esriSLSSolid",
        ["color"] = LayerStyleColorHelper.BuildRgbaNode(symbol.OutlineColor, 100),
        ["width"] = OutlineWidth(symbol)
    };

    private static double OutlineWidth(LayerSymbolStyleModel symbol) => Math.Clamp(symbol.OutlineWidth, 0, 24);

    private static double LineWidth(LayerSymbolStyleModel symbol) => Math.Max(0.5, OutlineWidth(symbol));

    private static double MarkerSize(LayerSymbolStyleModel symbol) => Math.Clamp(symbol.Size, 2, 64);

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
            result.OutlineWidth = 0;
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
        LayerStyleDrawingCodec.MatchesType(node, targetType);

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
