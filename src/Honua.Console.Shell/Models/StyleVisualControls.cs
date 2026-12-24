using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Honua.Console.Contracts;

namespace Honua.Console.Shell.Models;

public enum StyleVisualControl
{
    Fill,
    Stroke,
    Opacity,
    StrokeWidth
}

// Value is null when the control cannot show what the style holds, and then it never writes.
public sealed record StyleControlState(string? Value, string? Note)
{
    public static readonly StyleControlState SetByData = new(null, "Set by the data or zoom");
    public static readonly StyleControlState NotEditable = new(null, "Not editable here");
    public static readonly StyleControlState Unused = new(null, "Not used by this style");

    public bool IsEditable => Value is not null;
}

// The visual controls over one style document. Each control stands for one property of the first layer or symbol that
// draws features, and a change writes that property only.
public sealed partial class StyleVisualControls
{
    private const string UnsetColor = "#000000";
    private const string FillOutlineColor = "fill-outline-color";
    private const double OpaqueAlpha = 255;

    private static readonly JsonSerializerOptions ReadableText = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static readonly Dictionary<string, Dictionary<StyleVisualControl, PaintProperty>> PropertiesByLayerType = new(StringComparer.Ordinal)
    {
        ["fill"] = new()
        {
            [StyleVisualControl.Fill] = new("fill-color", UnsetColor, ReadColor),
            [StyleVisualControl.Stroke] = new(FillOutlineColor, UnsetColor, ReadColor),
            [StyleVisualControl.Opacity] = new("fill-opacity", "1", ReadOpacity)
        },
        ["line"] = new()
        {
            [StyleVisualControl.Stroke] = new("line-color", UnsetColor, ReadColor),
            [StyleVisualControl.Opacity] = new("line-opacity", "1", ReadOpacity),
            [StyleVisualControl.StrokeWidth] = new("line-width", "1", ReadLength)
        },
        ["circle"] = new()
        {
            [StyleVisualControl.Fill] = new("circle-color", UnsetColor, ReadColor),
            [StyleVisualControl.Stroke] = new("circle-stroke-color", UnsetColor, ReadColor),
            [StyleVisualControl.Opacity] = new("circle-opacity", "1", ReadOpacity),
            [StyleVisualControl.StrokeWidth] = new("circle-stroke-width", "0", ReadLength)
        }
    };

    private readonly JsonObject? _document;
    private readonly Dictionary<StyleVisualControl, ControlledProperty> _properties = [];

    private sealed record PaintProperty(string Name, string UnsetValue, Func<JsonNode?, string?> Read);

    private sealed record ControlledProperty(StyleControlState State, Action<string> Write);

    private StyleVisualControls(string content, HonuaOgcStyleEncoding mode)
    {
        try
        {
            _document = JsonNode.Parse(content) as JsonObject;
            if (_document is null)
            {
                return;
            }

            if (mode == HonuaOgcStyleEncoding.Esri)
            {
                ReadRenderer(_document);
            }
            else
            {
                ReadFirstDrawnLayer(_document);
            }
        }
        catch (Exception error) when (IsUnreadable(error))
        {
            _properties.Clear();
            LayerIds = [];
        }
    }

    // The layers whose properties the controls change; empty for a renderer.
    public IReadOnlyList<string> LayerIds { get; private set; } = [];

    public bool LeavesValuesAlone => States.Any(state => state == StyleControlState.SetByData || state == StyleControlState.NotEditable);

    public bool AnyEditable => States.Any(state => state.IsEditable);

    private IEnumerable<StyleControlState> States => Enum.GetValues<StyleVisualControl>().Select(control => this[control]);

    public StyleControlState this[StyleVisualControl control] =>
        _properties.TryGetValue(control, out var property) ? property.State : StyleControlState.NotEditable;

    public static StyleVisualControls Read(string content, HonuaOgcStyleEncoding mode) => new(content, mode);

    // The document with the given values, or null when none of them can be written.
    public string? Apply(IReadOnlyDictionary<StyleVisualControl, string?> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var changed = false;
        foreach (var (control, input) in values)
        {
            if (_properties.TryGetValue(control, out var property) && property.State.IsEditable && Normalize(control, input) is { } value)
            {
                property.Write(value);
                changed = true;
            }
        }

        try
        {
            return changed ? _document!.ToJsonString(ReadableText) : null;
        }
        catch (Exception error) when (IsUnreadable(error))
        {
            return null;
        }
    }

    // Text that is not JSON, that names a member twice, or that holds half of an escaped character pair.
    private static bool IsUnreadable(Exception error) => error is JsonException or ArgumentException or InvalidOperationException;

    private static string? Normalize(StyleVisualControl control, string? input)
    {
        if (control is StyleVisualControl.Fill or StyleVisualControl.Stroke)
        {
            return ReadColor(input);
        }

        if (!double.TryParse(input, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) || !double.IsFinite(number))
        {
            return null;
        }

        return Text(control == StyleVisualControl.Opacity ? Math.Clamp(number, 0, 1) : Math.Max(number, 0));
    }

    private void ReadFirstDrawnLayer(JsonObject style)
    {
        var layers = (style["layers"] as JsonArray)?.ToArray() ?? [];
        var index = Array.FindIndex(layers, candidate => candidate is JsonObject drawn && PropertiesByLayerType.ContainsKey(Text(drawn["type"]) ?? string.Empty));
        if (index < 0)
        {
            return;
        }

        var layer = layers[index]!.AsObject();
        var paintProperties = PropertiesByLayerType[Text(layer["type"])!];
        foreach (var control in Enum.GetValues<StyleVisualControl>())
        {
            _properties[control] = paintProperties.TryGetValue(control, out var property) ? InPaint(layer, property) : ReadOnly(StyleControlState.Unused);
        }

        LayerIds = [Text(layer["id"]) ?? string.Empty];
        if (layers.ElementAtOrDefault(index + 1) is JsonObject next && IsOutlineOf(next, layer))
        {
            _properties[StyleVisualControl.Stroke] = InPaint(next, PropertiesByLayerType["line"][StyleVisualControl.Stroke]);
            _properties[StyleVisualControl.StrokeWidth] = InPaint(next, PropertiesByLayerType["line"][StyleVisualControl.StrokeWidth]);
            LayerIds = [.. LayerIds, Text(next["id"])!];
        }
    }

    // The server stores the outline of a polygon as a line layer after the fill.
    private static bool IsOutlineOf(JsonObject candidate, JsonObject layer) =>
        Text(layer["type"]) == "fill"
        && Text(candidate["type"]) == "line"
        && Text(layer["source"]) is { } source
        && Text(candidate["source"]) == source
        && Text(candidate["id"]) == source + StyleRendererCoverage.OutlineSuffix;

    private ControlledProperty InPaint(JsonObject layer, PaintProperty property)
    {
        if (layer.ContainsKey("paint") && layer["paint"] is not JsonObject)
        {
            return ReadOnly(StyleControlState.NotEditable);
        }

        var state = layer["paint"] is JsonObject paint && paint.ContainsKey(property.Name)
            ? StateOf(paint[property.Name], property.Read)
            : new(UnsetValueOf(property), "Not set, map default shown");
        return new(state, value =>
        {
            if (layer["paint"] is not JsonObject target)
            {
                target = [];
                layer["paint"] = target;
            }

            target[property.Name] = ToNode(value);
        });
    }

    // The map draws an outline without a color of its own in the fill color.
    private string UnsetValueOf(PaintProperty property) =>
        property.Name == FillOutlineColor && this[StyleVisualControl.Fill].Value is { } fill ? fill : property.UnsetValue;

    private void ReadRenderer(JsonObject root)
    {
        if ((root["drawingInfo"] as JsonObject ?? root)["renderer"] is not JsonObject renderer)
        {
            return;
        }

        if (Text(renderer["type"]) is "uniqueValue" or "classBreaks")
        {
            foreach (var control in Enum.GetValues<StyleVisualControl>())
            {
                _properties[control] = ReadOnly(StyleControlState.SetByData);
            }

            return;
        }

        if (Text(renderer["type"]) == "simple" && renderer["symbol"] is JsonObject symbol)
        {
            ReadSymbol(symbol);
        }
    }

    private void ReadSymbol(JsonObject symbol)
    {
        switch (Text(symbol["type"]))
        {
            case "esriSLS":
                _properties[StyleVisualControl.Fill] = ReadOnly(StyleControlState.Unused);
                ReadStroke(symbol);

                // The server gives every line the same width, so another one could not be saved.
                _properties[StyleVisualControl.StrokeWidth] = ReadOnly(StyleControlState.NotEditable);
                break;
            case "esriSFS" when StyleRendererCoverage.IsEmptyFillStyle(Text(symbol["style"])):
                _properties[StyleVisualControl.Fill] = ReadOnly(StyleControlState.NotEditable);
                _properties[StyleVisualControl.Opacity] = ReadOnly(StyleControlState.NotEditable);
                ReadStroke(symbol["outline"] as JsonObject);
                return;
            case "esriSFS" or "esriSMS":
                _properties[StyleVisualControl.Fill] = SymbolColor(symbol);
                ReadStroke(symbol["outline"] as JsonObject);
                break;
            default:
                return;
        }

        _properties[StyleVisualControl.Opacity] = SymbolOpacity(symbol);
    }

    private void ReadStroke(JsonObject? stroke)
    {
        _properties[StyleVisualControl.Stroke] = stroke is null ? ReadOnly(StyleControlState.NotEditable) : SymbolColor(stroke);
        _properties[StyleVisualControl.StrokeWidth] = stroke is null
            ? ReadOnly(StyleControlState.NotEditable)
            : new(StateOf(stroke["width"], ReadLength), value => stroke["width"] = ToNode(value));
    }

    private static ControlledProperty SymbolColor(JsonObject symbol) =>
        ReadChannels(symbol) is { } channels
            ? new(new(Hex(channels[0], channels[1], channels[2]), null), value =>
            {
                var color = symbol["color"]!.AsArray();
                for (var channel = 0; channel < 3; channel++)
                {
                    color[channel] = int.Parse(value.AsSpan(1 + (channel * 2), 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                }
            })
            : ReadOnly(StyleControlState.NotEditable);

    private static ControlledProperty SymbolOpacity(JsonObject symbol) =>
        ReadChannels(symbol) is { } channels
            ? new(new(Text(channels.Length == 4 ? channels[3] / OpaqueAlpha : 1), null), value =>
            {
                var color = symbol["color"]!.AsArray();
                var alpha = (int)Math.Round(double.Parse(value, CultureInfo.InvariantCulture) * OpaqueAlpha);
                if (color.Count == 4)
                {
                    color[3] = alpha;
                }
                else
                {
                    color.Add(alpha);
                }
            })
            : ReadOnly(StyleControlState.NotEditable);

    private static int[]? ReadChannels(JsonObject symbol)
    {
        if (symbol["color"] is not JsonArray { Count: 3 or 4 } color)
        {
            return null;
        }

        var channels = color.Select(node => node is JsonValue value && value.TryGetValue<int>(out var channel) && channel is >= 0 and <= 255 ? channel : -1).ToArray();
        return channels.Contains(-1) ? null : channels;
    }

    private static ControlledProperty ReadOnly(StyleControlState state) => new(state, _ => { });

    private static StyleControlState StateOf(JsonNode? stored, Func<JsonNode?, string?> read) => stored switch
    {
        JsonArray or JsonObject => StyleControlState.SetByData,
        _ => read(stored) is { } value ? new(value, null) : StyleControlState.NotEditable
    };

    private static string? ReadColor(JsonNode? node) => ReadColor(Text(node));

    private static string? ReadColor(string? color)
    {
        if (color is null)
        {
            return null;
        }

        if (HexColor().IsMatch(color))
        {
            return color.Length == 7 ? color : string.Concat("#", string.Concat(color.Skip(1).Select(digit => new string(digit, 2))));
        }

        var channels = OpaqueRgbColor().Match(color).Groups["channel"].Captures.Select(channel => int.Parse(channel.ValueSpan, CultureInfo.InvariantCulture)).ToArray();
        return channels.Length == 3 && channels.All(channel => channel <= 255) ? Hex(channels[0], channels[1], channels[2]) : null;
    }

    private static string? ReadOpacity(JsonNode? node) => Number(node) is { } opacity and >= 0 and <= 1 ? Text(opacity) : null;

    private static string? ReadLength(JsonNode? node) => Number(node) is { } length and >= 0 ? Text(length) : null;

    private static double? Number(JsonNode? node) => node is JsonValue value && value.TryGetValue<double>(out var number) ? number : null;

    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static string Text(double number) => number.ToString(CultureInfo.InvariantCulture);

    private static string Hex(int red, int green, int blue) => $"#{red:x2}{green:x2}{blue:x2}";

    private static JsonNode ToNode(string value) => value.StartsWith('#') ? JsonValue.Create(value) : JsonValue.Create(double.Parse(value, CultureInfo.InvariantCulture));

    [GeneratedRegex(@"\A#([0-9a-fA-F]{3}|[0-9a-fA-F]{6})\z")]
    private static partial Regex HexColor();

    [GeneratedRegex(@"\Argba?\( *(?<channel>[0-9]{1,3}) *, *(?<channel>[0-9]{1,3}) *, *(?<channel>[0-9]{1,3}) *(, *1(\.0+)? *)?\)\z")]
    private static partial Regex OpaqueRgbColor();
}
