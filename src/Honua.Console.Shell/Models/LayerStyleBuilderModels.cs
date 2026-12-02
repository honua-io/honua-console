using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Honua.Console.Shell.Models;

public enum LayerGeometryKind
{
    Polygon,
    Line,
    Point
}

public enum LayerRendererType
{
    Simple,
    UniqueValue,
    ClassBreaks
}

public sealed class LayerSymbolStyleModel
{
    public string FillColor { get; set; } = "#2563eb";

    public string OutlineColor { get; set; } = "#1e3a8a";

    public int OpacityPercent { get; set; } = 75;

    // Point marker diameter in px (esriSMS.size).
    public double Size { get; set; } = 10;

    // Stroke/outline width in px (esriSLS.width or outline.width).
    public double OutlineWidth { get; set; } = 1.5;

    public LayerSymbolStyleModel Clone() => new()
    {
        FillColor = FillColor,
        OutlineColor = OutlineColor,
        OpacityPercent = OpacityPercent,
        Size = Size,
        OutlineWidth = OutlineWidth
    };
}

public sealed class LayerUniqueValueRow
{
    public string Value { get; set; } = string.Empty;

    public string Label { get; set; } = string.Empty;

    public LayerSymbolStyleModel Symbol { get; set; } = new();
}

public sealed class LayerClassBreakRow
{
    public double MinValue { get; set; }

    public double MaxValue { get; set; } = 100;

    public string Label { get; set; } = string.Empty;

    public LayerSymbolStyleModel Symbol { get; set; } = new();
}

public sealed class LayerLabelStyleModel
{
    public bool Enabled { get; set; }

    public string FieldName { get; set; } = string.Empty;

    public string TextColor { get; set; } = "#0f172a";

    public double FontSize { get; set; } = 11;

    public bool HaloEnabled { get; set; } = true;

    public string HaloColor { get; set; } = "#ffffff";
}

public sealed class LayerDrawingStyleModel
{
    public LayerGeometryKind GeometryKind { get; set; } = LayerGeometryKind.Polygon;

    public LayerRendererType RendererType { get; set; } = LayerRendererType.Simple;

    public int TransparencyPercent { get; set; }

    public LayerSymbolStyleModel SimpleSymbol { get; set; } = new();

    public string UniqueValueField { get; set; } = string.Empty;

    public LayerSymbolStyleModel DefaultSymbol { get; set; } = new()
    {
        FillColor = "#94a3b8",
        OutlineColor = "#475569",
        OpacityPercent = 65,
        Size = 8,
        OutlineWidth = 1
    };

    public string DefaultLabel { get; set; } = "Other";

    public List<LayerUniqueValueRow> UniqueValues { get; set; } = [];

    public string ClassBreaksField { get; set; } = string.Empty;

    public List<LayerClassBreakRow> ClassBreaks { get; set; } = [];

    public LayerLabelStyleModel Labels { get; set; } = new();
}

public sealed class LayerPopupFieldModel
{
    public string FieldName { get; set; } = string.Empty;

    public string Label { get; set; } = string.Empty;

    public bool Visible { get; set; } = true;
}

public sealed class LayerPopupStyleModel
{
    public string TitleTemplate { get; set; } = string.Empty;

    public string DescriptionTemplate { get; set; } = string.Empty;

    public List<LayerPopupFieldModel> FieldInfos { get; set; } = [];
}

public sealed record DrawingInfoParseResult(
    LayerDrawingStyleModel Model,
    bool IsValidJson,
    string? ErrorMessage = null);

public sealed record PopupInfoParseResult(
    LayerPopupStyleModel Model,
    bool IsValidJson,
    string? ErrorMessage = null);

public static class LayerStyleJsonCodec
{
    private static readonly JsonSerializerOptions WriteOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    private static readonly string[] SwatchPalette =
    [
        "#2563eb",
        "#059669",
        "#d97706",
        "#dc2626",
        "#7c3aed",
        "#0891b2",
        "#db2777",
        "#65a30d"
    ];

    public static string PaletteColor(int index) =>
        SwatchPalette[Math.Abs(index) % SwatchPalette.Length];

    public static LayerGeometryKind ClassifyGeometry(string? geometryType)
    {
        if (string.IsNullOrWhiteSpace(geometryType))
        {
            return LayerGeometryKind.Polygon;
        }

        var normalized = geometryType.Trim().ToLowerInvariant();
        if (normalized.Contains("point", StringComparison.Ordinal))
        {
            return LayerGeometryKind.Point;
        }

        if (normalized.Contains("line", StringComparison.Ordinal))
        {
            return LayerGeometryKind.Line;
        }

        return LayerGeometryKind.Polygon;
    }

    public static bool IsGeometryField(ConsoleLayerField field) =>
        field.Type?.Contains("geom", StringComparison.OrdinalIgnoreCase) == true;

    public static bool IsAttributeField(ConsoleLayerField field) =>
        !field.Removed && !IsGeometryField(field);

    public static bool IsNumericField(ConsoleLayerField field)
    {
        if (string.IsNullOrWhiteSpace(field.Type))
        {
            return false;
        }

        var normalized = field.Type.Trim().ToLowerInvariant();
        return normalized.Contains("int", StringComparison.Ordinal)
            || normalized.Contains("oid", StringComparison.Ordinal)
            || normalized.Contains("double", StringComparison.Ordinal)
            || normalized.Contains("float", StringComparison.Ordinal)
            || normalized.Contains("single", StringComparison.Ordinal)
            || normalized.Contains("decimal", StringComparison.Ordinal)
            || normalized.Contains("numeric", StringComparison.Ordinal)
            || normalized.Contains("real", StringComparison.Ordinal)
            || normalized.Contains("number", StringComparison.Ordinal)
            || normalized.Contains("money", StringComparison.Ordinal);
    }

    public static LayerDrawingStyleModel CreateDefaultDrawing(
        LayerGeometryKind geometryKind,
        IReadOnlyList<ConsoleLayerField>? fields = null)
    {
        var model = new LayerDrawingStyleModel
        {
            GeometryKind = geometryKind,
            SimpleSymbol = CreateDefaultSymbol(geometryKind, PaletteColor(0)),
            DefaultSymbol = CreateDefaultSymbol(geometryKind, "#94a3b8")
        };

        var attributeFields = (fields ?? []).Where(IsAttributeField).ToArray();
        if (attributeFields.Length > 0)
        {
            model.UniqueValueField = attributeFields[0].Name;
            model.Labels.FieldName = attributeFields[0].Name;
            var numericField = attributeFields.FirstOrDefault(IsNumericField);
            model.ClassBreaksField = (numericField ?? attributeFields[0]).Name;
        }

        return model;
    }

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

    public static DrawingInfoParseResult ParseDrawingInfo(
        string? json,
        string? geometryType = null,
        IReadOnlyList<ConsoleLayerField>? fields = null)
    {
        var fallbackGeometry = ClassifyGeometry(geometryType);
        var model = CreateDefaultDrawing(fallbackGeometry, fields);

        if (string.IsNullOrWhiteSpace(json))
        {
            return new DrawingInfoParseResult(model, IsValidJson: true);
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return new DrawingInfoParseResult(model, IsValidJson: false, "drawingInfo must be a JSON object.");
            }

            var root = doc.RootElement;

            if (TryGetNumber(root, "transparency", out var transparency))
            {
                model.TransparencyPercent = Math.Clamp((int)Math.Round(transparency), 0, 100);
            }

            if (root.TryGetProperty("renderer", out var renderer) && renderer.ValueKind == JsonValueKind.Object)
            {
                // If caller did not provide geometryType, infer it from the stored symbol type.
                if (string.IsNullOrWhiteSpace(geometryType) && TryInferGeometryFromRenderer(renderer) is { } inferred)
                {
                    model.GeometryKind = inferred;
                }

                var rendererType = TryGetString(renderer, "type");
                if (string.Equals(rendererType, "uniqueValue", StringComparison.OrdinalIgnoreCase))
                {
                    model.RendererType = LayerRendererType.UniqueValue;
                    model.UniqueValueField = TryGetString(renderer, "field1")
                        ?? TryGetString(renderer, "field")
                        ?? model.UniqueValueField;
                    model.DefaultLabel = TryGetString(renderer, "defaultLabel") ?? model.DefaultLabel;
                    if (renderer.TryGetProperty("defaultSymbol", out var defaultSym) && defaultSym.ValueKind == JsonValueKind.Object)
                    {
                        model.DefaultSymbol = ParseSymbol(defaultSym, model.GeometryKind);
                    }

                    if (renderer.TryGetProperty("uniqueValueInfos", out var infos) && infos.ValueKind == JsonValueKind.Array)
                    {
                        var idx = 0;
                        foreach (var item in infos.EnumerateArray())
                        {
                            if (item.ValueKind != JsonValueKind.Object)
                            {
                                continue;
                            }

                            var value = ReadScalarAsString(item, "value");
                            var label = TryGetString(item, "label") ?? value;
                            var symbol = item.TryGetProperty("symbol", out var sym) && sym.ValueKind == JsonValueKind.Object
                                ? ParseSymbol(sym, model.GeometryKind)
                                : CreateDefaultSymbol(model.GeometryKind, PaletteColor(idx));

                            model.UniqueValues.Add(new LayerUniqueValueRow
                            {
                                Value = value,
                                Label = label,
                                Symbol = symbol
                            });
                            idx++;
                        }
                    }
                }
                else if (string.Equals(rendererType, "classBreaks", StringComparison.OrdinalIgnoreCase))
                {
                    model.RendererType = LayerRendererType.ClassBreaks;
                    model.ClassBreaksField = TryGetString(renderer, "field") ?? model.ClassBreaksField;
                    model.DefaultLabel = TryGetString(renderer, "defaultLabel") ?? model.DefaultLabel;
                    if (renderer.TryGetProperty("defaultSymbol", out var defaultSym) && defaultSym.ValueKind == JsonValueKind.Object)
                    {
                        model.DefaultSymbol = ParseSymbol(defaultSym, model.GeometryKind);
                    }

                    var runningMin = TryGetNumber(renderer, "minValue", out var minVal) ? minVal : 0;
                    if (renderer.TryGetProperty("classBreakInfos", out var breaks) && breaks.ValueKind == JsonValueKind.Array)
                    {
                        var idx = 0;
                        foreach (var item in breaks.EnumerateArray())
                        {
                            if (item.ValueKind != JsonValueKind.Object)
                            {
                                continue;
                            }

                            var min = TryGetNumber(item, "classMinValue", out var itemMin) ? itemMin : runningMin;
                            var max = TryGetNumber(item, "classMaxValue", out var itemMax) ? itemMax : min;
                            var label = TryGetString(item, "label")
                                ?? string.Create(CultureInfo.InvariantCulture, $"{min} – {max}");
                            var symbol = item.TryGetProperty("symbol", out var sym) && sym.ValueKind == JsonValueKind.Object
                                ? ParseSymbol(sym, model.GeometryKind)
                                : CreateDefaultSymbol(model.GeometryKind, PaletteColor(idx));

                            model.ClassBreaks.Add(new LayerClassBreakRow
                            {
                                MinValue = min,
                                MaxValue = max,
                                Label = label,
                                Symbol = symbol
                            });
                            runningMin = max;
                            idx++;
                        }
                    }
                }
                else
                {
                    model.RendererType = LayerRendererType.Simple;
                    if (renderer.TryGetProperty("symbol", out var sym) && sym.ValueKind == JsonValueKind.Object)
                    {
                        model.SimpleSymbol = ParseSymbol(sym, model.GeometryKind);
                    }
                }
            }

            if (root.TryGetProperty("labelingInfo", out var labeling)
                && labeling.ValueKind == JsonValueKind.Array
                && labeling.GetArrayLength() > 0)
            {
                var first = labeling[0];
                if (first.ValueKind == JsonValueKind.Object)
                {
                    model.Labels.Enabled = true;
                    var extractedField = ExtractLabelField(first);
                    if (!string.IsNullOrWhiteSpace(extractedField))
                    {
                        model.Labels.FieldName = extractedField;
                    }

                    if (first.TryGetProperty("symbol", out var textSym) && textSym.ValueKind == JsonValueKind.Object)
                    {
                        if (textSym.TryGetProperty("color", out var textColor))
                        {
                            var (hex, _) = ParseRgbaColor(textColor, "#0f172a", 100);
                            model.Labels.TextColor = hex;
                        }

                        if (textSym.TryGetProperty("haloColor", out var haloColor) && haloColor.ValueKind == JsonValueKind.Array)
                        {
                            var (hex, alpha) = ParseRgbaColor(haloColor, "#ffffff", 100);
                            model.Labels.HaloColor = hex;
                            model.Labels.HaloEnabled = alpha > 0;
                        }
                        else if (TryGetNumber(textSym, "haloSize", out var haloSize))
                        {
                            model.Labels.HaloEnabled = haloSize > 0;
                        }
                        else
                        {
                            model.Labels.HaloEnabled = false;
                        }

                        if (textSym.TryGetProperty("font", out var font)
                            && font.ValueKind == JsonValueKind.Object
                            && TryGetNumber(font, "size", out var fontSize)
                            && fontSize > 0)
                        {
                            model.Labels.FontSize = fontSize;
                        }
                    }
                }
            }

            return new DrawingInfoParseResult(model, IsValidJson: true);
        }
        catch (JsonException ex)
        {
            return new DrawingInfoParseResult(model, IsValidJson: false, ex.Message);
        }
    }

    public static string SerializeDrawingInfo(LayerDrawingStyleModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        var root = new JsonObject();
        var renderer = new JsonObject();

        switch (model.RendererType)
        {
            case LayerRendererType.UniqueValue:
                renderer["type"] = "uniqueValue";
                renderer["field1"] = model.UniqueValueField ?? string.Empty;
                renderer["defaultSymbol"] = BuildSymbolNode(model.DefaultSymbol, model.GeometryKind);
                renderer["defaultLabel"] = string.IsNullOrWhiteSpace(model.DefaultLabel) ? "Other" : model.DefaultLabel;
                var uvArray = new JsonArray();
                foreach (var row in model.UniqueValues)
                {
                    uvArray.Add(new JsonObject
                    {
                        ["value"] = row.Value ?? string.Empty,
                        ["label"] = string.IsNullOrWhiteSpace(row.Label) ? (row.Value ?? string.Empty) : row.Label,
                        ["symbol"] = BuildSymbolNode(row.Symbol, model.GeometryKind)
                    });
                }

                renderer["uniqueValueInfos"] = uvArray;
                break;

            case LayerRendererType.ClassBreaks:
                renderer["type"] = "classBreaks";
                renderer["field"] = model.ClassBreaksField ?? string.Empty;
                renderer["minValue"] = model.ClassBreaks.Count > 0 ? model.ClassBreaks[0].MinValue : 0d;
                renderer["defaultSymbol"] = BuildSymbolNode(model.DefaultSymbol, model.GeometryKind);
                renderer["defaultLabel"] = string.IsNullOrWhiteSpace(model.DefaultLabel) ? "Other" : model.DefaultLabel;
                var cbArray = new JsonArray();
                foreach (var row in model.ClassBreaks)
                {
                    var defaultLabel = string.Create(CultureInfo.InvariantCulture, $"{row.MinValue} – {row.MaxValue}");
                    cbArray.Add(new JsonObject
                    {
                        ["classMinValue"] = row.MinValue,
                        ["classMaxValue"] = row.MaxValue,
                        ["label"] = string.IsNullOrWhiteSpace(row.Label) ? defaultLabel : row.Label,
                        ["symbol"] = BuildSymbolNode(row.Symbol, model.GeometryKind)
                    });
                }

                renderer["classBreakInfos"] = cbArray;
                break;

            default:
                renderer["type"] = "simple";
                renderer["symbol"] = BuildSymbolNode(model.SimpleSymbol, model.GeometryKind);
                break;
        }

        root["renderer"] = renderer;
        root["transparency"] = Math.Clamp(model.TransparencyPercent, 0, 100);

        if (model.Labels.Enabled)
        {
            var fieldName = model.Labels.FieldName?.Trim() ?? string.Empty;
            var labelSymbol = new JsonObject
            {
                ["type"] = "esriTS",
                ["color"] = BuildRgbaNode(model.Labels.TextColor, 100),
                ["font"] = new JsonObject
                {
                    ["family"] = "sans-serif",
                    ["size"] = Math.Clamp(model.Labels.FontSize, 6, 48),
                    ["style"] = "normal",
                    ["weight"] = "bold"
                }
            };

            if (model.Labels.HaloEnabled)
            {
                labelSymbol["haloColor"] = BuildRgbaNode(model.Labels.HaloColor, 100);
                labelSymbol["haloSize"] = 1.5;
            }

            var labelClass = new JsonObject
            {
                ["labelPlacement"] = LabelPlacementFor(model.GeometryKind),
                ["labelExpression"] = string.IsNullOrEmpty(fieldName) ? string.Empty : $"[{fieldName}]",
                ["labelExpressionInfo"] = new JsonObject
                {
                    ["expression"] = string.IsNullOrEmpty(fieldName) ? string.Empty : $"$feature.{fieldName}"
                },
                ["useCodedValues"] = true,
                ["symbol"] = labelSymbol
            };

            root["labelingInfo"] = new JsonArray { labelClass };
        }

        return root.ToJsonString(WriteOptions);
    }

    public static PopupInfoParseResult ParsePopupInfo(
        string? json,
        IReadOnlyList<ConsoleLayerField>? fields = null)
    {
        var model = new LayerPopupStyleModel();
        var availableFields = (fields ?? []).Where(IsAttributeField).ToArray();

        if (string.IsNullOrWhiteSpace(json))
        {
            foreach (var field in availableFields)
            {
                model.FieldInfos.Add(new LayerPopupFieldModel
                {
                    FieldName = field.Name,
                    Label = string.IsNullOrWhiteSpace(field.Alias) ? field.Name : field.Alias,
                    Visible = !field.Hidden
                });
            }

            return new PopupInfoParseResult(model, IsValidJson: true);
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                SeedFields(model, availableFields, defaultVisible: true);
                return new PopupInfoParseResult(model, IsValidJson: false, "popupInfo must be a JSON object.");
            }

            var root = doc.RootElement;
            model.TitleTemplate = TryGetString(root, "title") ?? string.Empty;
            model.DescriptionTemplate = TryGetString(root, "description") ?? string.Empty;

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var hadFieldInfos = false;

            if (root.TryGetProperty("fieldInfos", out var fieldInfos) && fieldInfos.ValueKind == JsonValueKind.Array)
            {
                hadFieldInfos = true;
                foreach (var item in fieldInfos.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    var fieldName = TryGetString(item, "fieldName");
                    if (string.IsNullOrWhiteSpace(fieldName))
                    {
                        continue;
                    }

                    var label = TryGetString(item, "label") ?? fieldName;
                    var visible = !item.TryGetProperty("visible", out var vis) || vis.ValueKind != JsonValueKind.False;

                    model.FieldInfos.Add(new LayerPopupFieldModel
                    {
                        FieldName = fieldName,
                        Label = label,
                        Visible = visible
                    });
                    seen.Add(fieldName);
                }
            }

            foreach (var field in availableFields)
            {
                if (seen.Contains(field.Name))
                {
                    continue;
                }

                model.FieldInfos.Add(new LayerPopupFieldModel
                {
                    FieldName = field.Name,
                    Label = string.IsNullOrWhiteSpace(field.Alias) ? field.Name : field.Alias,
                    Visible = hadFieldInfos ? false : !field.Hidden
                });
            }

            return new PopupInfoParseResult(model, IsValidJson: true);
        }
        catch (JsonException ex)
        {
            SeedFields(model, availableFields, defaultVisible: true);
            return new PopupInfoParseResult(model, IsValidJson: false, ex.Message);
        }
    }

    public static string SerializePopupInfo(LayerPopupStyleModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        var root = new JsonObject
        {
            ["title"] = model.TitleTemplate ?? string.Empty
        };

        if (!string.IsNullOrWhiteSpace(model.DescriptionTemplate))
        {
            root["description"] = model.DescriptionTemplate;
        }

        var fieldInfos = new JsonArray();
        foreach (var field in model.FieldInfos)
        {
            if (string.IsNullOrWhiteSpace(field.FieldName))
            {
                continue;
            }

            fieldInfos.Add(new JsonObject
            {
                ["fieldName"] = field.FieldName,
                ["label"] = string.IsNullOrWhiteSpace(field.Label) ? field.FieldName : field.Label,
                ["visible"] = field.Visible
            });
        }

        root["fieldInfos"] = fieldInfos;
        return root.ToJsonString(WriteOptions);
    }

    public static (int R, int G, int B, int A) HexToRgba(string? hex, int opacityPercent)
    {
        var clean = (hex ?? string.Empty).Trim().TrimStart('#');
        int r = 37, g = 99, b = 235;

        if (clean.Length == 3
            && int.TryParse(new string(clean[0], 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var r3)
            && int.TryParse(new string(clean[1], 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var g3)
            && int.TryParse(new string(clean[2], 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b3))
        {
            r = r3;
            g = g3;
            b = b3;
        }
        else if (clean.Length >= 6
            && int.TryParse(clean[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var r6)
            && int.TryParse(clean[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var g6)
            && int.TryParse(clean[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b6))
        {
            r = r6;
            g = g6;
            b = b6;
        }

        var alpha = (int)Math.Round(Math.Clamp(opacityPercent, 0, 100) * 2.55);
        return (r, g, b, alpha);
    }

    public static (string Hex, int OpacityPercent) RgbaToHex(int r, int g, int b, int a)
    {
        var cr = Math.Clamp(r, 0, 255);
        var cg = Math.Clamp(g, 0, 255);
        var cb = Math.Clamp(b, 0, 255);
        var ca = Math.Clamp(a, 0, 255);
        var hex = string.Create(CultureInfo.InvariantCulture, $"#{cr:x2}{cg:x2}{cb:x2}");
        var opacity = Math.Clamp((int)Math.Round(ca / 2.55), 0, 100);
        return (hex, opacity);
    }

    private static void SeedFields(LayerPopupStyleModel model, IReadOnlyList<ConsoleLayerField> fields, bool defaultVisible)
    {
        foreach (var field in fields)
        {
            model.FieldInfos.Add(new LayerPopupFieldModel
            {
                FieldName = field.Name,
                Label = string.IsNullOrWhiteSpace(field.Alias) ? field.Name : field.Alias,
                Visible = defaultVisible && !field.Hidden
            });
        }
    }

    private static JsonObject BuildSymbolNode(LayerSymbolStyleModel symbol, LayerGeometryKind geometryKind)
    {
        var outlineWidth = Math.Clamp(symbol.OutlineWidth, 0, 24);
        var size = Math.Clamp(symbol.Size, 2, 64);

        return geometryKind switch
        {
            LayerGeometryKind.Point => new JsonObject
            {
                ["type"] = "esriSMS",
                ["style"] = "esriSMSCircle",
                ["color"] = BuildRgbaNode(symbol.FillColor, symbol.OpacityPercent),
                ["size"] = size,
                ["outline"] = new JsonObject
                {
                    ["type"] = "esriSLS",
                    ["style"] = "esriSLSSolid",
                    ["color"] = BuildRgbaNode(symbol.OutlineColor, 100),
                    ["width"] = outlineWidth
                }
            },
            LayerGeometryKind.Line => new JsonObject
            {
                ["type"] = "esriSLS",
                ["style"] = "esriSLSSolid",
                ["color"] = BuildRgbaNode(symbol.FillColor, symbol.OpacityPercent),
                ["width"] = Math.Max(0.5, outlineWidth)
            },
            _ => new JsonObject
            {
                ["type"] = "esriSFS",
                ["style"] = "esriSFSSolid",
                ["color"] = BuildRgbaNode(symbol.FillColor, symbol.OpacityPercent),
                ["outline"] = new JsonObject
                {
                    ["type"] = "esriSLS",
                    ["style"] = "esriSLSSolid",
                    ["color"] = BuildRgbaNode(symbol.OutlineColor, 100),
                    ["width"] = outlineWidth
                }
            }
        };
    }

    private static JsonArray BuildRgbaNode(string hex, int opacityPercent)
    {
        var (r, g, b, a) = HexToRgba(hex, opacityPercent);
        return new JsonArray { r, g, b, a };
    }

    private static LayerSymbolStyleModel ParseSymbol(JsonElement sym, LayerGeometryKind geometryKind)
    {
        var result = CreateDefaultSymbol(geometryKind, "#2563eb");

        if (sym.TryGetProperty("color", out var color))
        {
            var (hex, opacity) = ParseRgbaColor(color, result.FillColor, result.OpacityPercent);
            result.FillColor = hex;
            result.OpacityPercent = opacity;
            if (geometryKind == LayerGeometryKind.Line)
            {
                result.OutlineColor = hex;
            }
        }

        if (TryGetNumber(sym, "size", out var size) && size > 0)
        {
            result.Size = size;
        }

        if (TryGetNumber(sym, "width", out var width) && width >= 0)
        {
            result.OutlineWidth = width;
        }

        if (sym.TryGetProperty("outline", out var outline) && outline.ValueKind == JsonValueKind.Object)
        {
            if (outline.TryGetProperty("color", out var outlineColor))
            {
                var (hex, _) = ParseRgbaColor(outlineColor, result.OutlineColor, 100);
                result.OutlineColor = hex;
            }

            if (TryGetNumber(outline, "width", out var outlineWidth) && outlineWidth >= 0)
            {
                result.OutlineWidth = outlineWidth;
            }
        }

        return result;
    }

    private static LayerGeometryKind? TryInferGeometryFromRenderer(JsonElement renderer)
    {
        if (renderer.TryGetProperty("symbol", out var sym) && TryInferGeometryFromSymbol(sym) is { } fromSimple)
        {
            return fromSimple;
        }

        if (renderer.TryGetProperty("defaultSymbol", out var defSym) && TryInferGeometryFromSymbol(defSym) is { } fromDef)
        {
            return fromDef;
        }

        if (renderer.TryGetProperty("uniqueValueInfos", out var uvs) && uvs.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in uvs.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Object
                    && item.TryGetProperty("symbol", out var itemSym)
                    && TryInferGeometryFromSymbol(itemSym) is { } fromItem)
                {
                    return fromItem;
                }
            }
        }

        if (renderer.TryGetProperty("classBreakInfos", out var cbs) && cbs.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in cbs.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Object
                    && item.TryGetProperty("symbol", out var itemSym)
                    && TryInferGeometryFromSymbol(itemSym) is { } fromItem)
                {
                    return fromItem;
                }
            }
        }

        return null;
    }

    private static LayerGeometryKind? TryInferGeometryFromSymbol(JsonElement sym)
    {
        if (sym.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var type = TryGetString(sym, "type");
        if (string.Equals(type, "esriSMS", StringComparison.OrdinalIgnoreCase)
            || string.Equals(type, "esriPMS", StringComparison.OrdinalIgnoreCase))
        {
            return LayerGeometryKind.Point;
        }

        if (string.Equals(type, "esriSLS", StringComparison.OrdinalIgnoreCase))
        {
            return LayerGeometryKind.Line;
        }

        if (string.Equals(type, "esriSFS", StringComparison.OrdinalIgnoreCase))
        {
            return LayerGeometryKind.Polygon;
        }

        return null;
    }

    private static string? ExtractLabelField(JsonElement labelClass)
    {
        if (labelClass.TryGetProperty("labelExpressionInfo", out var info)
            && info.ValueKind == JsonValueKind.Object
            && TryGetString(info, "expression") is { } expr
            && !string.IsNullOrWhiteSpace(expr))
        {
            var trimmed = expr.Trim();
            if (trimmed.StartsWith("$feature.", StringComparison.OrdinalIgnoreCase))
            {
                return trimmed["$feature.".Length..].Trim();
            }

            if (trimmed.StartsWith("$feature[", StringComparison.OrdinalIgnoreCase) && trimmed.EndsWith(']'))
            {
                return trimmed["$feature[".Length..^1].Trim(' ', '"', '\'');
            }
        }

        if (TryGetString(labelClass, "labelExpression") is { } legacy && !string.IsNullOrWhiteSpace(legacy))
        {
            var open = legacy.IndexOf('[');
            var close = legacy.IndexOf(']', open + 1);
            if (open >= 0 && close > open + 1)
            {
                return legacy[(open + 1)..close].Trim();
            }

            return legacy.Trim();
        }

        return null;
    }

    private static string LabelPlacementFor(LayerGeometryKind geometryKind) => geometryKind switch
    {
        LayerGeometryKind.Point => "esriServerPointLabelPlacementAboveRight",
        LayerGeometryKind.Line => "esriServerLinePlacementAboveAlong",
        _ => "esriServerPolygonPlacementAlwaysHorizontal"
    };

    private static (string Hex, int OpacityPercent) ParseRgbaColor(JsonElement element, string fallbackHex, int fallbackOpacity)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            var values = new List<int>(4);
            foreach (var channel in element.EnumerateArray())
            {
                if (channel.ValueKind == JsonValueKind.Number && channel.TryGetInt32(out var v))
                {
                    values.Add(v);
                }
            }

            if (values.Count >= 3)
            {
                return RgbaToHex(values[0], values[1], values[2], values.Count >= 4 ? values[3] : 255);
            }
        }
        else if (element.ValueKind == JsonValueKind.String && element.GetString() is { } s && s.StartsWith('#'))
        {
            return (s, fallbackOpacity);
        }

        return (fallbackHex, fallbackOpacity);
    }

    private static string? TryGetString(JsonElement obj, string propertyName) =>
        obj.TryGetProperty(propertyName, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;

    private static string ReadScalarAsString(JsonElement obj, string propertyName)
    {
        if (!obj.TryGetProperty(propertyName, out var prop))
        {
            return string.Empty;
        }

        return prop.ValueKind switch
        {
            JsonValueKind.String => prop.GetString() ?? string.Empty,
            JsonValueKind.Number => prop.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => string.Empty
        };
    }

    private static bool TryGetNumber(JsonElement obj, string propertyName, out double value)
    {
        if (obj.TryGetProperty(propertyName, out var prop)
            && prop.ValueKind == JsonValueKind.Number
            && prop.TryGetDouble(out value))
        {
            return true;
        }

        value = 0;
        return false;
    }
}
