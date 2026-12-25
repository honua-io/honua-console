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

    internal static readonly string[] DefaultSymbolMembers = ["defaultSymbol", "defaultLabel"];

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
            SimpleSymbol = LayerStyleSymbolCodec.CreateSymbolForMissing(geometryKind),
            DefaultSymbol = CreateSymbolForOtherValues(geometryKind)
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

    public static LayerSymbolStyleModel CreateSymbolForOtherValues(LayerGeometryKind geometryKind) =>
        LayerStyleSymbolCodec.CreateDefaultSymbol(geometryKind, "#94a3b8");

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
        if (root["renderer"] is JsonObject || root.Count == 0 || !ShowsDefaultRenderer(model))
        {
            root["renderer"] = MergeRendererNode(root["renderer"] as JsonObject, model);
        }

        if (model.TransparencyPercent != Read(root, ReadTransparencyPercent) || model.SourceJson is null)
        {
            root["transparency"] = Math.Clamp(model.TransparencyPercent, 0, 100);
        }

        LayerStyleLabelCodec.MergeLabelsNode(root, model);
        return root.ToJsonString(WriteOptions);
    }

    private static bool ShowsDefaultRenderer(LayerDrawingStyleModel model) =>
        model.RendererType == LayerRendererType.Simple
        && model.SimpleSymbol == LayerStyleSymbolCodec.CreateSymbolForMissing(model.GeometryKind);

    private static int ReadTransparencyPercent(JsonElement root) =>
        LayerStyleColorHelper.GetDoubleOrNull(root, "transparency") is { } transparency
            ? Math.Clamp((int)Math.Round(transparency), 0, 100)
            : 0;

    private static void ApplyDrawingRoot(JsonElement root, string? geometryType, LayerDrawingStyleModel model)
    {
        model.TransparencyPercent = ReadTransparencyPercent(root);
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
        model.UniqueValueField = ReadUniqueValueField(renderer);
        ApplyDefaultSymbol(renderer, model);

        if (!renderer.TryGetProperty("uniqueValueInfos", out var infos) || infos.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        foreach (var item in infos.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            model.UniqueValues.Add(ParseUniqueValueRow(item, model.GeometryKind));
        }
    }

    private static string ReadUniqueValueField(JsonElement renderer) =>
        LayerStyleColorHelper.GetStringOrNull(renderer, "field1")
        ?? LayerStyleColorHelper.GetStringOrNull(renderer, "field")
        ?? string.Empty;

    private static LayerUniqueValueRow ParseUniqueValueRow(JsonElement item, LayerGeometryKind kind) => new()
    {
        Value = LayerStyleColorHelper.ReadScalarAsString(item, "value"),
        Label = LayerStyleColorHelper.GetStringOrNull(item, "label") ?? string.Empty,
        Symbol = ParseRowSymbol(item, kind),
        SourceJson = item.GetRawText()
    };

    private static LayerSymbolStyleModel ParseRowSymbol(JsonElement row, LayerGeometryKind kind) =>
        row.TryGetProperty("symbol", out var symbol) && symbol.ValueKind == JsonValueKind.Object
            ? LayerStyleSymbolCodec.ParseSymbol(symbol, kind)
            : LayerStyleSymbolCodec.CreateSymbolForMissing(kind);

    private static void ParseClassBreaksRenderer(JsonElement renderer, LayerDrawingStyleModel model)
    {
        model.RendererType = LayerRendererType.ClassBreaks;
        model.ClassBreaksField = LayerStyleColorHelper.GetStringOrNull(renderer, "field") ?? string.Empty;
        model.ClassBreaksMinValue = LayerStyleColorHelper.GetDoubleOrNull(renderer, "minValue");
        ApplyDefaultSymbol(renderer, model);

        if (!renderer.TryGetProperty("classBreakInfos", out var breaks) || breaks.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        model.ClassBreaks.AddRange(breaks.EnumerateArray()
            .Where(item => item.ValueKind == JsonValueKind.Object)
            .Select(item => ParseClassBreakRow(item, model.GeometryKind)));
    }

    private static LayerClassBreakRow ParseClassBreakRow(JsonElement item, LayerGeometryKind kind)
    {
        var min = LayerStyleColorHelper.GetDoubleOrNull(item, "classMinValue");
        return new LayerClassBreakRow
        {
            MinValue = min,
            MaxValue = LayerStyleColorHelper.GetDoubleOrNull(item, "classMaxValue") ?? min ?? 0,
            Label = LayerStyleColorHelper.GetStringOrNull(item, "label") ?? string.Empty,
            Symbol = ParseRowSymbol(item, kind),
            SourceJson = item.GetRawText()
        };
    }

    private static void ApplyDefaultSymbol(JsonElement renderer, LayerDrawingStyleModel model)
    {
        model.DefaultLabel = LayerStyleColorHelper.GetStringOrNull(renderer, "defaultLabel") ?? string.Empty;
        model.DefaultSymbol = renderer.TryGetProperty("defaultSymbol", out var symbol) && symbol.ValueKind == JsonValueKind.Object
            ? LayerStyleSymbolCodec.ParseSymbol(symbol, model.GeometryKind)
            : null;
    }

    private static T Read<T>(JsonObject node, Func<JsonElement, T> read)
    {
        using var document = JsonDocument.Parse(node.ToJsonString());
        return read(document.RootElement);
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
        if (existing is not null && (!existing.ContainsKey("type") || MatchesType(existing, "simple")))
        {
            LayerStyleSymbolCodec.MergeStoredSymbol(existing, model.SimpleSymbol, model.GeometryKind);
            return existing;
        }

        return new JsonObject
        {
            ["type"] = "simple",
            ["symbol"] = LayerStyleSymbolCodec.MergeSymbolNode(null, model.SimpleSymbol, model.GeometryKind)
        };
    }

    private static JsonObject MergeUniqueValueNode(JsonObject? existing, LayerDrawingStyleModel model)
    {
        var stored = OfType(existing, "uniqueValue");
        var node = stored ?? StartClassRenderer(existing, "uniqueValue");
        if (stored is null || Read(stored, ReadUniqueValueField) != model.UniqueValueField)
        {
            node["field1"] = model.UniqueValueField;
        }

        MergeDefaultSymbol(node, model);
        MergeRows(node, "uniqueValueInfos", model.UniqueValues.Select(row => MergeUniqueValueRow(row, model.GeometryKind)));
        return node;
    }

    // Both class renderers draw other values in the same way, so a new one takes that symbol over exactly as it is stored.
    private static JsonObject StartClassRenderer(JsonObject? replaced, string type)
    {
        var node = replaced is not null && DrawsOtherValues(replaced) ? CopyMembers(replaced, DefaultSymbolMembers) : [];
        node["type"] = type;
        return node;
    }

    internal static bool DrawsOtherValues(JsonObject renderer) =>
        (MatchesType(renderer, "uniqueValue") || MatchesType(renderer, "classBreaks")) && renderer["defaultSymbol"] is JsonObject;

    internal static JsonObject CopyMembers(JsonObject owner, IEnumerable<string> members) =>
        new(members.Where(owner.ContainsKey).Select(member => KeyValuePair.Create(member, owner[member]?.DeepClone())));

    private static JsonObject MergeUniqueValueRow(LayerUniqueValueRow row, LayerGeometryKind kind)
    {
        var entry = StartRow(row.SourceJson, row.Symbol, kind);
        var shown = row.SourceJson is null ? null : Read(entry, item => ParseUniqueValueRow(item, kind));
        if (shown?.Value != row.Value)
        {
            entry["value"] = row.Value ?? string.Empty;
        }

        if (shown?.Label != row.Label)
        {
            entry["label"] = string.IsNullOrWhiteSpace(row.Label) ? (row.Value ?? string.Empty) : row.Label;
        }

        return entry;
    }

    private static JsonObject MergeClassBreaksNode(JsonObject? existing, LayerDrawingStyleModel model)
    {
        var stored = OfType(existing, "classBreaks");
        var node = stored ?? StartClassRenderer(existing, "classBreaks");
        if (stored is null || ReadText(stored, "field") != model.ClassBreaksField)
        {
            node["field"] = model.ClassBreaksField;
        }

        MergeNumber(node, "minValue", model.ClassBreaksMinValue);
        MergeDefaultSymbol(node, model);
        MergeRows(node, "classBreakInfos", model.ClassBreaks.Select((_, index) => MergeClassBreakRow(model, index)));
        return node;
    }

    private static JsonObject MergeClassBreakRow(LayerDrawingStyleModel model, int index)
    {
        var row = model.ClassBreaks[index];
        var kind = model.GeometryKind;
        var entry = StartRow(row.SourceJson, row.Symbol, kind);
        var shown = row.SourceJson is null ? null : Read(entry, item => ParseClassBreakRow(item, kind));
        MergeNumber(entry, "classMinValue", row.MinValue);
        if (shown?.MaxValue != row.MaxValue)
        {
            entry["classMaxValue"] = row.MaxValue;
        }

        if (shown?.Label != row.Label)
        {
            entry["label"] = string.IsNullOrWhiteSpace(row.Label) ? RangeLabel(model.ClassBreakStart(index), row.MaxValue) : row.Label;
        }

        return entry;
    }

    public static string RangeLabel(double? min, double max) => min is { } start
        ? string.Create(CultureInfo.InvariantCulture, $"{start} – {max}")
        : string.Create(CultureInfo.InvariantCulture, $"≤ {max}");

    private static JsonObject StartRow(string? sourceJson, LayerSymbolStyleModel symbol, LayerGeometryKind kind)
    {
        if (sourceJson is null)
        {
            return new JsonObject { ["symbol"] = LayerStyleSymbolCodec.MergeSymbolNode(null, symbol, kind) };
        }

        var row = LayerStyleColorHelper.ParseBaseObject(sourceJson);
        LayerStyleSymbolCodec.MergeStoredSymbol(row, symbol, kind);
        return row;
    }

    private static void MergeRows(JsonObject renderer, string member, IEnumerable<JsonObject> rows)
    {
        var merged = new JsonArray([.. rows]);
        if (merged.Count > 0 || renderer[member] is JsonArray)
        {
            renderer[member] = merged;
        }
    }

    private static void MergeNumber(JsonObject node, string member, double? value)
    {
        if (value == Read(node, element => LayerStyleColorHelper.GetDoubleOrNull(element, member)))
        {
            return;
        }

        if (value is { } number)
        {
            node[member] = number;
            return;
        }

        node.Remove(member);
    }

    private static void MergeDefaultSymbol(JsonObject node, LayerDrawingStyleModel model)
    {
        if (model.DefaultSymbol is null)
        {
            if (node["defaultSymbol"] is JsonObject)
            {
                node.Remove("defaultSymbol");
                node.Remove("defaultLabel");
            }

            return;
        }

        node["defaultSymbol"] = LayerStyleSymbolCodec.MergeSymbolNode(
            node["defaultSymbol"] as JsonObject,
            model.DefaultSymbol,
            model.GeometryKind);
        if (ReadText(node, "defaultLabel") != model.DefaultLabel)
        {
            node["defaultLabel"] = string.IsNullOrWhiteSpace(model.DefaultLabel) ? "Other" : model.DefaultLabel;
        }
    }

    internal static string ReadText(JsonObject node, string member) =>
        Read(node, element => LayerStyleColorHelper.GetStringOrNull(element, member)) ?? string.Empty;

    private static JsonObject? OfType(JsonObject? node, string type) =>
        node is not null && MatchesType(node, type) ? node : null;

    internal static bool MatchesType(JsonObject node, string expectedType) =>
        node["type"] is JsonValue type
        && type.TryGetValue<string>(out var current)
        && string.Equals(current, expectedType, StringComparison.OrdinalIgnoreCase);
}
