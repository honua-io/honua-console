using System.Text.Json;
using System.Text.Json.Nodes;

namespace Honua.Console.Shell.Models;

internal static class LayerStyleLabelCodec
{
    public static void ParseLabels(JsonElement root, LayerLabelStyleModel labels)
    {
        if (!root.TryGetProperty("labelingInfo", out var labeling)
            || labeling.ValueKind != JsonValueKind.Array
            || labeling.GetArrayLength() == 0)
        {
            return;
        }

        var first = labeling[0];
        if (first.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        labels.Enabled = true;
        ApplyLabelField(first, labels);
        if (first.TryGetProperty("symbol", out var textSym) && textSym.ValueKind == JsonValueKind.Object)
        {
            ApplyLabelSymbol(textSym, labels);
        }
    }

    public static void MergeLabelsNode(JsonObject root, LayerDrawingStyleModel model)
    {
        var shown = ReadLabels(root);
        if (!model.Labels.Enabled)
        {
            if (shown.Enabled) root.Remove("labelingInfo");
            return;
        }

        if (shown == model.Labels)
        {
            return;
        }

        var array = root["labelingInfo"] as JsonArray ?? new JsonArray();
        root["labelingInfo"] = array;
        if (!shown.Enabled)
        {
            StartLabelClass(array, model);
            return;
        }

        MergeLabelClass(array[0]!.AsObject(), model.Labels, shown);
    }

    private static void StartLabelClass(JsonArray array, LayerDrawingStyleModel model)
    {
        var labelClass = new JsonObject
        {
            ["labelPlacement"] = LabelPlacementFor(model.GeometryKind),
            ["useCodedValues"] = true,
            ["symbol"] = BuildLabelSymbol(model.Labels)
        };
        MergeLabelExpression(labelClass, model.Labels);
        if (array.Count > 0) array.RemoveAt(0);
        array.Insert(0, labelClass);
    }

    private static void MergeLabelClass(JsonObject labelClass, LayerLabelStyleModel labels, LayerLabelStyleModel shown)
    {
        if (labels.FieldName != shown.FieldName)
        {
            MergeLabelExpression(labelClass, labels);
        }

        if ((labels with { FieldName = shown.FieldName, HasCustomExpression = shown.HasCustomExpression }) == shown)
        {
            return;
        }

        if (labelClass["symbol"] is JsonObject symbol)
        {
            MergeLabelSymbol(symbol, labels, shown);
            return;
        }

        labelClass["symbol"] = BuildLabelSymbol(labels);
    }

    internal static LayerLabelStyleModel ReadLabels(JsonObject root)
    {
        using var document = JsonDocument.Parse(root.ToJsonString());
        var labels = new LayerLabelStyleModel();
        ParseLabels(document.RootElement, labels);
        return labels;
    }

    private static void ApplyLabelField(JsonElement labelClass, LayerLabelStyleModel labels)
    {
        labels.FieldName = string.Empty;
        var expr = ReadArcadeExpression(labelClass);
        if (!string.IsNullOrWhiteSpace(expr))
        {
            var simpleField = TryExtractSimpleArcadeField(expr);
            labels.FieldName = simpleField ?? string.Empty;
            labels.HasCustomExpression = simpleField is null;
            return;
        }

        if (LayerStyleColorHelper.GetStringOrNull(labelClass, "labelExpression") is { } legacy
            && !string.IsNullOrWhiteSpace(legacy))
        {
            var simpleLegacy = TryExtractSimpleLegacyField(legacy);
            labels.FieldName = simpleLegacy ?? string.Empty;
            labels.HasCustomExpression = simpleLegacy is null;
        }
    }

    private static void ApplyLabelSymbol(JsonElement textSym, LayerLabelStyleModel labels)
    {
        if (textSym.TryGetProperty("color", out var textColor))
        {
            var (hex, _) = LayerStyleColorHelper.ParseRgbaColor(textColor, "#0f172a", 100);
            labels.TextColor = hex;
        }

        ApplyLabelHalo(textSym, labels);
        if (textSym.TryGetProperty("font", out var font)
            && font.ValueKind == JsonValueKind.Object
            && LayerStyleColorHelper.GetDoubleOrNull(font, "size") is > 0 and var fontSize)
        {
            labels.FontSize = fontSize;
        }
    }

    private static void ApplyLabelHalo(JsonElement textSym, LayerLabelStyleModel labels)
    {
        if (textSym.TryGetProperty("haloColor", out var haloColor) && haloColor.ValueKind == JsonValueKind.Array)
        {
            var (hex, alpha) = LayerStyleColorHelper.ParseRgbaColor(haloColor, "#ffffff", 100);
            labels.HaloColor = hex;
            labels.HaloEnabled = alpha > 0;
            return;
        }

        labels.HaloEnabled = LayerStyleColorHelper.GetDoubleOrNull(textSym, "haloSize") is > 0;
    }

    private static void MergeLabelExpression(JsonObject labelClass, LayerLabelStyleModel labels)
    {
        var fieldName = labels.FieldName?.Trim() ?? string.Empty;
        if (labels.HasCustomExpression && fieldName.Length == 0)
        {
            return;
        }

        labelClass["labelExpression"] = fieldName.Length == 0 ? string.Empty : $"[{fieldName}]";
        var exprInfo = labelClass["labelExpressionInfo"] as JsonObject ?? new JsonObject();
        exprInfo["expression"] = fieldName.Length == 0 ? string.Empty : $"$feature.{fieldName}";
        labelClass["labelExpressionInfo"] = exprInfo;
    }

    private static JsonObject BuildLabelSymbol(LayerLabelStyleModel labels)
    {
        var symbol = new JsonObject
        {
            ["type"] = "esriTS",
            ["color"] = LayerStyleColorHelper.BuildRgbaNode(labels.TextColor, 100),
            ["font"] = BuildFont(labels)
        };
        if (labels.HaloEnabled) AddHalo(symbol, labels);
        return symbol;
    }

    private static JsonObject BuildFont(LayerLabelStyleModel labels) => new()
    {
        ["family"] = "sans-serif",
        ["style"] = "normal",
        ["weight"] = "bold",
        ["size"] = FontSize(labels)
    };

    private static double FontSize(LayerLabelStyleModel labels) => Math.Clamp(labels.FontSize, 6, 48);

    private static void MergeLabelSymbol(JsonObject symbol, LayerLabelStyleModel labels, LayerLabelStyleModel shown)
    {
        if (labels.TextColor != shown.TextColor)
        {
            symbol["color"] = LayerStyleColorHelper.WithHex(symbol["color"], labels.TextColor, 100);
        }

        if (labels.FontSize != shown.FontSize)
        {
            if (symbol["font"] is JsonObject font) font["size"] = FontSize(labels);
            else symbol["font"] = BuildFont(labels);
        }

        MergeHalo(symbol, labels, shown);
    }

    private static void MergeHalo(JsonObject symbol, LayerLabelStyleModel labels, LayerLabelStyleModel shown)
    {
        if (labels.HaloEnabled == shown.HaloEnabled)
        {
            if (labels.HaloEnabled && labels.HaloColor != shown.HaloColor)
            {
                symbol["haloColor"] = LayerStyleColorHelper.WithHex(symbol["haloColor"], labels.HaloColor, 100);
            }

            return;
        }

        if (labels.HaloEnabled)
        {
            AddHalo(symbol, labels);
            return;
        }

        symbol.Remove("haloColor");
        symbol.Remove("haloSize");
    }

    private static void AddHalo(JsonObject symbol, LayerLabelStyleModel labels)
    {
        symbol["haloColor"] = LayerStyleColorHelper.BuildRgbaNode(labels.HaloColor, 100);
        symbol["haloSize"] ??= 1.5;
    }

    private static string? ReadArcadeExpression(JsonElement labelClass) =>
        labelClass.TryGetProperty("labelExpressionInfo", out var info) && info.ValueKind == JsonValueKind.Object
            ? LayerStyleColorHelper.GetStringOrNull(info, "expression")
            : null;

    private static string? TryExtractSimpleArcadeField(string expr)
    {
        var trimmed = expr.Trim();
        if (trimmed.StartsWith("$feature.", StringComparison.OrdinalIgnoreCase))
        {
            var candidate = trimmed["$feature.".Length..].Trim();
            return IsSimpleIdentifier(candidate) ? candidate : null;
        }

        if (trimmed.StartsWith("$feature[", StringComparison.OrdinalIgnoreCase) && trimmed.EndsWith(']'))
        {
            var candidate = trimmed["$feature[".Length..^1].Trim(' ', '"', '\'');
            return IsSimpleIdentifier(candidate) ? candidate : null;
        }

        return null;
    }

    private static string? TryExtractSimpleLegacyField(string legacy)
    {
        var trimmed = legacy.Trim();
        if (trimmed.StartsWith('[') && trimmed.EndsWith(']'))
        {
            var candidate = trimmed[1..^1].Trim();
            return IsSimpleIdentifier(candidate) ? candidate : null;
        }

        return IsSimpleIdentifier(trimmed) ? trimmed : null;
    }

    private static bool IsSimpleIdentifier(string text) =>
        text.Length > 0 && text.All(ch => char.IsLetterOrDigit(ch) || ch == '_');

    private static string LabelPlacementFor(LayerGeometryKind geometryKind) => geometryKind switch
    {
        LayerGeometryKind.Point => "esriServerPointLabelPlacementAboveRight",
        LayerGeometryKind.Line => "esriServerLinePlacementAboveAlong",
        _ => "esriServerPolygonPlacementAlwaysHorizontal"
    };
}
