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
        if (!model.Labels.Enabled)
        {
            root.Remove("labelingInfo");
            return;
        }

        if (ReadLabels(root) == model.Labels)
        {
            return;
        }

        var array = root["labelingInfo"] as JsonArray ?? new JsonArray();
        var labelClass = EnsureFirstLabelClass(array, model.GeometryKind);
        MergeLabelExpression(labelClass, model.Labels);
        labelClass["symbol"] = MergeLabelSymbol(labelClass["symbol"] as JsonObject, model.Labels);
        root["labelingInfo"] = array;
    }

    private static LayerLabelStyleModel ReadLabels(JsonObject root)
    {
        using var document = JsonDocument.Parse(root.ToJsonString());
        var labels = new LayerLabelStyleModel();
        ParseLabels(document.RootElement, labels);
        return labels;
    }

    private static JsonObject EnsureFirstLabelClass(JsonArray array, LayerGeometryKind geometryKind)
    {
        if (array.Count > 0 && array[0] is JsonObject existingClass)
        {
            return existingClass;
        }

        var created = CreateNewLabelClass(geometryKind);
        if (array.Count == 0)
        {
            array.Add(created);
        }
        else
        {
            array[0] = created;
        }

        return created;
    }

    private static void ApplyLabelField(JsonElement labelClass, LayerLabelStyleModel labels)
    {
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

    private static JsonObject CreateNewLabelClass(LayerGeometryKind geometryKind) => new()
    {
        ["labelPlacement"] = LabelPlacementFor(geometryKind),
        ["useCodedValues"] = true
    };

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

    private static JsonObject MergeLabelSymbol(JsonObject? existing, LayerLabelStyleModel labels)
    {
        var sym = existing ?? new JsonObject { ["type"] = "esriTS" };
        sym["type"] = "esriTS";
        sym["color"] = LayerStyleColorHelper.BuildRgbaNode(labels.TextColor, 100);

        var font = sym["font"] as JsonObject ?? new JsonObject
        {
            ["family"] = "sans-serif",
            ["style"] = "normal",
            ["weight"] = "bold"
        };
        font["size"] = Math.Clamp(labels.FontSize, 6, 48);
        sym["font"] = font;
        ApplyLabelHaloNodes(sym, labels);
        return sym;
    }

    private static void ApplyLabelHaloNodes(JsonObject sym, LayerLabelStyleModel labels)
    {
        if (labels.HaloEnabled)
        {
            sym["haloColor"] = LayerStyleColorHelper.BuildRgbaNode(labels.HaloColor, 100);
            sym["haloSize"] ??= 1.5;
            return;
        }

        sym.Remove("haloColor");
        sym.Remove("haloSize");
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
