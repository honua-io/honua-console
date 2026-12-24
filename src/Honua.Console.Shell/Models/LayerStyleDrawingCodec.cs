using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Honua.Console.Shell.Models;

internal static class LayerStyleDrawingCodec
{
    internal static readonly JsonSerializerOptions WriteOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    public static string RendererTypeName(LayerRendererType type) => type switch
    {
        LayerRendererType.UniqueValue => "uniqueValue",
        LayerRendererType.ClassBreaks => "classBreaks",
        _ => "simple"
    };

    public static LayerDrawingStyleModel CreateDefaultDrawing(
        LayerGeometryKind geometryKind,
        IReadOnlyList<ConsoleLayerField>? fields = null)
    {
        var model = new LayerDrawingStyleModel
        {
            GeometryKind = geometryKind,
            SimpleSymbol = LayerStyleSymbolCodec.CreateDefaultSymbol(geometryKind, LayerStyleColorHelper.PaletteColor(0)),
            DefaultSymbol = LayerStyleSymbolCodec.CreateDefaultSymbol(geometryKind, "#94a3b8")
        };

        var attributeFields = (fields ?? []).Where(LayerStyleColorHelper.IsAttributeField).ToArray();
        if (attributeFields.Length == 0)
        {
            return model;
        }

        model.UniqueValueField = attributeFields[0].Name;
        model.Labels.FieldName = attributeFields[0].Name;
        model.ClassBreaksField = (attributeFields.FirstOrDefault(LayerStyleColorHelper.IsNumericField) ?? attributeFields[0]).Name;
        return model;
    }

    public static DrawingInfoParseResult ParseDrawingInfo(
        string? json,
        string? geometryType = null,
        IReadOnlyList<ConsoleLayerField>? fields = null)
    {
        var model = CreateDefaultDrawing(LayerStyleColorHelper.ClassifyGeometry(geometryType), fields);
        if (string.IsNullOrWhiteSpace(json))
        {
            return DrawingInfoParseResult.Valid(model);
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return DrawingInfoParseResult.Invalid(model, "drawingInfo must be a JSON object.");
            }

            model.SourceJson = json;
            ApplyDrawingRoot(doc.RootElement, geometryType, model);
            return DrawingInfoParseResult.Valid(model);
        }
        catch (JsonException ex)
        {
            return DrawingInfoParseResult.Invalid(model, ex.Message);
        }
    }

    public static string SerializeDrawingInfo(LayerDrawingStyleModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        var root = LayerStyleColorHelper.ParseBaseObject(model.SourceJson);
        root["renderer"] = MergeRendererNode(root["renderer"] as JsonObject, model);
        root["transparency"] = Math.Clamp(model.TransparencyPercent, 0, 100);
        LayerStyleLabelCodec.MergeLabelsNode(root, model);
        return root.ToJsonString(WriteOptions);
    }

    private static void ApplyDrawingRoot(JsonElement root, string? geometryType, LayerDrawingStyleModel model)
    {
        if (LayerStyleColorHelper.GetDoubleOrNull(root, "transparency") is { } transparency)
        {
            model.TransparencyPercent = Math.Clamp((int)Math.Round(transparency), 0, 100);
        }

        if (root.TryGetProperty("renderer", out var renderer) && renderer.ValueKind == JsonValueKind.Object)
        {
            ApplyRenderer(renderer, geometryType, model);
        }

        LayerStyleLabelCodec.ParseLabels(root, model.Labels);
    }

    private static void ApplyRenderer(JsonElement renderer, string? geometryType, LayerDrawingStyleModel model)
    {
        if (string.IsNullOrWhiteSpace(geometryType)
            && LayerStyleSymbolCodec.InferGeometryFromRenderer(renderer) is { } inferred)
        {
            model.GeometryKind = inferred;
        }

        var rendererType = LayerStyleColorHelper.GetStringOrNull(renderer, "type");
        if (string.Equals(rendererType, "uniqueValue", StringComparison.OrdinalIgnoreCase))
        {
            ParseUniqueValueRenderer(renderer, model);
            return;
        }

        if (string.Equals(rendererType, "classBreaks", StringComparison.OrdinalIgnoreCase))
        {
            ParseClassBreaksRenderer(renderer, model);
            return;
        }

        if (!string.IsNullOrWhiteSpace(rendererType)
            && !string.Equals(rendererType, "simple", StringComparison.OrdinalIgnoreCase))
        {
            model.UnmodeledRendererType = rendererType;
        }

        ParseSimpleRenderer(renderer, model);
    }

    private static void ParseSimpleRenderer(JsonElement renderer, LayerDrawingStyleModel model)
    {
        model.RendererType = LayerRendererType.Simple;
        if (renderer.TryGetProperty("symbol", out var sym) && sym.ValueKind == JsonValueKind.Object)
        {
            model.SimpleSymbol = LayerStyleSymbolCodec.ParseSymbol(sym, model.GeometryKind);
        }
    }

    private static void ParseUniqueValueRenderer(JsonElement renderer, LayerDrawingStyleModel model)
    {
        model.RendererType = LayerRendererType.UniqueValue;
        model.UniqueValueField = LayerStyleColorHelper.GetStringOrNull(renderer, "field1")
            ?? LayerStyleColorHelper.GetStringOrNull(renderer, "field")
            ?? model.UniqueValueField;
        ApplyDefaultSymbol(renderer, model);

        if (!renderer.TryGetProperty("uniqueValueInfos", out var infos) || infos.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        foreach (var item in infos.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            model.UniqueValues.Add(ParseUniqueValueRow(item, model.GeometryKind, model.UniqueValues.Count));
        }
    }

    private static LayerUniqueValueRow ParseUniqueValueRow(JsonElement item, LayerGeometryKind kind, int idx)
    {
        var value = LayerStyleColorHelper.ReadScalarAsString(item, "value");
        var label = LayerStyleColorHelper.GetStringOrNull(item, "label") ?? value;
        var symbol = item.TryGetProperty("symbol", out var sym) && sym.ValueKind == JsonValueKind.Object
            ? LayerStyleSymbolCodec.ParseSymbol(sym, kind)
            : LayerStyleSymbolCodec.CreateDefaultSymbol(kind, LayerStyleColorHelper.PaletteColor(idx));

        return new LayerUniqueValueRow
        {
            Value = value,
            Label = label,
            Symbol = symbol,
            SourceJson = item.GetRawText()
        };
    }

    private static void ParseClassBreaksRenderer(JsonElement renderer, LayerDrawingStyleModel model)
    {
        model.RendererType = LayerRendererType.ClassBreaks;
        model.ClassBreaksField = LayerStyleColorHelper.GetStringOrNull(renderer, "field") ?? model.ClassBreaksField;
        ApplyDefaultSymbol(renderer, model);

        if (!renderer.TryGetProperty("classBreakInfos", out var breaks) || breaks.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        var runningMin = LayerStyleColorHelper.GetDoubleOrNull(renderer, "minValue") ?? 0d;
        foreach (var item in breaks.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            var row = ParseClassBreakRow(item, model, runningMin);
            model.ClassBreaks.Add(row);
            runningMin = row.MaxValue;
        }
    }

    private static LayerClassBreakRow ParseClassBreakRow(
        JsonElement item,
        LayerDrawingStyleModel model,
        double runningMin)
    {
        var min = LayerStyleColorHelper.GetDoubleOrNull(item, "classMinValue") ?? runningMin;
        var max = LayerStyleColorHelper.GetDoubleOrNull(item, "classMaxValue") ?? min;
        var label = LayerStyleColorHelper.GetStringOrNull(item, "label")
            ?? string.Create(CultureInfo.InvariantCulture, $"{min} – {max}");
        var fallbackColor = LayerStyleColorHelper.PaletteColor(model.ClassBreaks.Count);
        var symbol = item.TryGetProperty("symbol", out var sym) && sym.ValueKind == JsonValueKind.Object
            ? LayerStyleSymbolCodec.ParseSymbol(sym, model.GeometryKind)
            : LayerStyleSymbolCodec.CreateDefaultSymbol(model.GeometryKind, fallbackColor);

        return new LayerClassBreakRow
        {
            MinValue = min,
            MaxValue = max,
            Label = label,
            Symbol = symbol,
            SourceJson = item.GetRawText()
        };
    }

    private static void ApplyDefaultSymbol(JsonElement renderer, LayerDrawingStyleModel model)
    {
        model.DefaultLabel = LayerStyleColorHelper.GetStringOrNull(renderer, "defaultLabel") ?? model.DefaultLabel;
        if (renderer.TryGetProperty("defaultSymbol", out var defaultSym) && defaultSym.ValueKind == JsonValueKind.Object)
        {
            model.DefaultSymbol = LayerStyleSymbolCodec.ParseSymbol(defaultSym, model.GeometryKind);
        }
    }

    private static JsonObject MergeRendererNode(JsonObject? existing, LayerDrawingStyleModel model)
    {
        if (!string.IsNullOrEmpty(model.UnmodeledRendererType)
            && existing is not null
            && MatchesType(existing, model.UnmodeledRendererType))
        {
            return existing;
        }

        return model.RendererType switch
        {
            LayerRendererType.UniqueValue => MergeUniqueValueNode(existing, model),
            LayerRendererType.ClassBreaks => MergeClassBreaksNode(existing, model),
            _ => MergeSimpleNode(existing, model)
        };
    }

    private static JsonObject MergeSimpleNode(JsonObject? existing, LayerDrawingStyleModel model)
    {
        var node = ReuseRendererIfTypeMatches(existing, "simple");
        node["type"] = "simple";
        node["symbol"] = LayerStyleSymbolCodec.MergeSymbolNode(
            node["symbol"] as JsonObject,
            model.SimpleSymbol,
            model.GeometryKind);
        return node;
    }

    private static JsonObject MergeUniqueValueNode(JsonObject? existing, LayerDrawingStyleModel model)
    {
        var node = ReuseRendererIfTypeMatches(existing, "uniqueValue");
        node["type"] = "uniqueValue";
        node["field1"] = model.UniqueValueField ?? string.Empty;
        node["defaultSymbol"] = LayerStyleSymbolCodec.MergeSymbolNode(
            node["defaultSymbol"] as JsonObject,
            model.DefaultSymbol,
            model.GeometryKind);
        node["defaultLabel"] = string.IsNullOrWhiteSpace(model.DefaultLabel) ? "Other" : model.DefaultLabel;
        node["uniqueValueInfos"] = BuildUniqueValueArray(model);
        return node;
    }

    private static JsonArray BuildUniqueValueArray(LayerDrawingStyleModel model)
    {
        var array = new JsonArray();
        foreach (var row in model.UniqueValues)
        {
            var entry = LayerStyleColorHelper.ParseBaseObject(row.SourceJson);
            entry["value"] = row.Value ?? string.Empty;
            entry["label"] = string.IsNullOrWhiteSpace(row.Label) ? (row.Value ?? string.Empty) : row.Label;
            entry["symbol"] = LayerStyleSymbolCodec.MergeSymbolNode(
                entry["symbol"] as JsonObject,
                row.Symbol,
                model.GeometryKind);
            array.Add(entry);
        }

        return array;
    }

    private static JsonObject MergeClassBreaksNode(JsonObject? existing, LayerDrawingStyleModel model)
    {
        var node = ReuseRendererIfTypeMatches(existing, "classBreaks");
        node["type"] = "classBreaks";
        node["field"] = model.ClassBreaksField ?? string.Empty;
        node["minValue"] = model.ClassBreaks.Count > 0 ? model.ClassBreaks[0].MinValue : 0d;
        node["defaultSymbol"] = LayerStyleSymbolCodec.MergeSymbolNode(
            node["defaultSymbol"] as JsonObject,
            model.DefaultSymbol,
            model.GeometryKind);
        node["defaultLabel"] = string.IsNullOrWhiteSpace(model.DefaultLabel) ? "Other" : model.DefaultLabel;
        node["classBreakInfos"] = BuildClassBreaksArray(model);
        return node;
    }

    private static JsonArray BuildClassBreaksArray(LayerDrawingStyleModel model)
    {
        var array = new JsonArray();
        foreach (var row in model.ClassBreaks)
        {
            var defaultLabel = string.Create(CultureInfo.InvariantCulture, $"{row.MinValue} – {row.MaxValue}");
            var entry = LayerStyleColorHelper.ParseBaseObject(row.SourceJson);
            entry["classMinValue"] = row.MinValue;
            entry["classMaxValue"] = row.MaxValue;
            entry["label"] = string.IsNullOrWhiteSpace(row.Label) ? defaultLabel : row.Label;
            entry["symbol"] = LayerStyleSymbolCodec.MergeSymbolNode(
                entry["symbol"] as JsonObject,
                row.Symbol,
                model.GeometryKind);
            array.Add(entry);
        }

        return array;
    }

    private static JsonObject ReuseRendererIfTypeMatches(JsonObject? existing, string expectedType) =>
        existing is not null && MatchesType(existing, expectedType) ? existing : new JsonObject();

    internal static bool MatchesType(JsonObject node, string expectedType) =>
        node["type"] is JsonValue type
        && type.TryGetValue<string>(out var current)
        && string.Equals(current, expectedType, StringComparison.OrdinalIgnoreCase);
}
