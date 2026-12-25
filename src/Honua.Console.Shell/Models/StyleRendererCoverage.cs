using System.Drawing;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Honua.Console.Shell.Models;

// What the server writes again when it stores a style from drawingInfo. A layer's own style gets its tile source
// rebuilt on every save, so that source never holds an author's zoom range.
public sealed record StyleRewrite(IReadOnlyCollection<string> StyleNames)
{
    public bool RebuildsTileSource { get; init; }
}

// Storing drawingInfo replaces the whole MapLibre style with one converted from the renderer. Only what this class
// recognizes comes back unchanged from that conversion; everything else is reported as lost.
public static partial class StyleRendererCoverage
{
    private const string SymbologyMetadataKey = "honua:geoservicesSymbology";
    internal const string OutlineSuffix = "-outline";
    private const double StoredSourceMaxZoom = 22;
    private const double ServedSourceMaxZoom = 18;

    private const double PixelsPerPoint = 96d / 72d;
    private const double SizeTolerancePixels = 0.01;

    // The server gives every simple line this width, whatever its style says.
    private const double ServedLineWidthPixels = 2;

    private const string DrawnOtherwise = "the way features are drawn by attribute value, or by a symbol other than a plain marker, line or fill";

    private const string HiddenFillColor = "the color of a fill that is invisible";

    private static readonly string[] ClassFieldMembers = ["field", "field1", "field2", "field3", "normalizationField"];

    private static readonly Dictionary<string, double> UnsetSizes = new()
    {
        ["circle-radius"] = 5,
        ["circle-stroke-width"] = 0,
        ["line-width"] = 1
    };

    private static readonly double[][] LineStyleDashes = [[4, 2], [1, 2], [4, 2, 1, 2], [4, 2, 1, 2, 1, 2]];

    private sealed record DrawnLayer(string SymbolType, string LayerType, IReadOnlyDictionary<string, Func<JsonElement, bool>> Paint)
    {
        public string ColorProperty => $"{LayerType}-color";
    }

    private static readonly DrawnLayer Circle = new("esriSMS", "circle", new Dictionary<string, Func<JsonElement, bool>>
    {
        ["circle-color"] = IsColor,
        ["circle-radius"] = IsLength,
        ["circle-opacity"] = IsOpacity,
        ["circle-stroke-color"] = IsColor,
        ["circle-stroke-width"] = IsLength,
        ["circle-stroke-opacity"] = IsOpacity
    });

    private static readonly DrawnLayer Line = new("esriSLS", "line", new Dictionary<string, Func<JsonElement, bool>>
    {
        ["line-color"] = IsColor,
        ["line-width"] = IsLength,
        ["line-opacity"] = IsOpacity,
        ["line-dasharray"] = IsLineStyleDash
    });

    private static readonly DrawnLayer Fill = new("esriSFS", "fill", new Dictionary<string, Func<JsonElement, bool>>
    {
        ["fill-color"] = IsColor,
        ["fill-opacity"] = IsOpacity,
        ["fill-outline-color"] = IsColor
    });

    // Fill before line: in a polygon style the line layer is the outline.
    private static readonly DrawnLayer[] DrawnLayers = [Fill, Circle, Line];

    public static IReadOnlyList<string> FindLosses(string storedStyleJson, string drawingInfoJson, StyleRewrite rewrite)
    {
        ArgumentNullException.ThrowIfNull(rewrite);
        try
        {
            using var style = JsonDocument.Parse(storedStyleJson);
            using var drawingInfo = JsonDocument.Parse(drawingInfoJson);
            return style.RootElement.ValueKind == JsonValueKind.Object
                ? FindLosses(style.RootElement, SimpleSymbol(drawingInfo.RootElement), rewrite)
                : ["the stored style, which is not a JSON object"];
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException)
        {
            return ["the stored style, which could not be read"];
        }
    }

    // The parts of a submitted drawingInfo that FindLosses would report once the server has stored it. The server itself
    // refuses text that is not JSON or has no renderer.
    public static IReadOnlyList<string> FindLossesOfNextEdit(string submittedDrawingInfoJson)
    {
        try
        {
            using var drawingInfo = JsonDocument.Parse(submittedDrawingInfoJson);
            return Member(drawingInfo.RootElement, "renderer") is { ValueKind: JsonValueKind.Object } renderer
                ? FindLossesOfNextEdit(drawingInfo.RootElement, renderer)
                : [];
        }
        catch (JsonException)
        {
            return [];
        }
        catch (InvalidOperationException)
        {
            return ["text with half of an escaped character pair"];
        }
    }

    private static List<string> FindLossesOfNextEdit(JsonElement drawingInfo, JsonElement renderer)
    {
        var losses = new List<string>();
        if (SimpleSymbol(drawingInfo) is { } symbol && DrawnBy(symbol) is { } drawn)
        {
            losses.AddRange(ClassFieldMembers.Where(member => Text(renderer, member) is { Length: > 0 }).Select(member => $"“{member}” of the renderer"));
            losses.AddRange(FindSubmittedSizeLosses(symbol, drawn));
            losses.AddRange(FindHiddenFillLosses(symbol, NumberOrText(drawingInfo, "transparency") ?? 0));
        }
        else
        {
            losses.Add(DrawnOtherwise);
        }

        if (Member(drawingInfo, "labelingInfo") is { ValueKind: JsonValueKind.Array } labels && labels.GetArrayLength() > 0)
        {
            losses.Add("the map labels");
        }

        return losses;
    }

    private static IEnumerable<string> FindSubmittedSizeLosses(JsonElement symbol, DrawnLayer drawn)
    {
        if (drawn == Line)
        {
            return Member(symbol, "width") is not { ValueKind: not JsonValueKind.Null } width || IsSameSize(Pixels(symbol, "width"), ServedLineWidthPixels)
                ? []
                : [$"the line width {width}, because the server gives every line {(ServedLineWidthPixels / PixelsPerPoint).ToString(CultureInfo.InvariantCulture)} pt"];
        }

        return new[]
        {
            drawn == Circle && Pixels(symbol, "size") < 0 ? "the negative “size” of the symbol" : null,
            Member(symbol, "outline") is { } outline && Pixels(outline, "width") < 0 ? "the negative “width” of the outline" : null
        }.OfType<string>();
    }

    private static DrawnLayer? DrawnBy(JsonElement symbol) => DrawnLayers.FirstOrDefault(candidate => candidate.SymbolType == Text(symbol, "type"));

    private static bool IsSameSize(double? pixels, double? shownPixels) =>
        pixels is { } size && shownPixels is { } shown && Math.Abs(size - shown) < SizeTolerancePixels;

    private static List<string> FindLosses(JsonElement style, JsonElement? symbol, StyleRewrite rewrite)
    {
        var losses = new List<string>();
        foreach (var member in style.EnumerateObject())
        {
            AddStyleMemberLosses(member, rewrite, losses);
        }

        var layers = Member(style, "layers") is { ValueKind: JsonValueKind.Array } array ? array.EnumerateArray().ToArray() : [];
        var drawn = symbol is { } shown ? DrawnBy(shown) : null;
        if (drawn is null)
        {
            losses.Add(DrawnOtherwise);
            drawn = DrawnLayers.FirstOrDefault(candidate => layers.Any(layer => Text(layer, "type") == candidate.LayerType));
        }

        var primaryIndex = Array.FindIndex(layers, layer => drawn is not null && Text(layer, "type") == drawn.LayerType);
        if (primaryIndex < 0)
        {
            losses.AddRange(layers.Select(DescribeLayer));
            losses.AddRange(FindSourceLosses(style, tileSource: null, rewrite));
            return losses.Count > 0 ? losses : ["the stored style, which has no layers"];
        }

        var primary = layers[primaryIndex];
        var outlineIndex = drawn == Fill && primaryIndex + 1 < layers.Length && IsOutlineOf(layers[primaryIndex + 1], primary) ? primaryIndex + 1 : -1;
        AddLayerLosses(primary, drawn!, losses);
        JsonElement? outline = outlineIndex > 0 ? layers[outlineIndex] : null;
        AddOutlineLosses(primary, outline, losses);
        losses.AddRange(FindHiddenFillLosses(symbol));
        losses.AddRange(FindSizeLosses(primary, outline, symbol));
        losses.AddRange(layers.Where((_, index) => index != primaryIndex && index != outlineIndex).Select(DescribeLayer));
        losses.AddRange(FindSourceLosses(style, Text(primary, "source"), rewrite));
        return losses;
    }

    private static string[] FindHiddenFillLosses(JsonElement? symbol, double transparency = 0) =>
        symbol is { } fill && HidesFillColor(fill, transparency) ? [HiddenFillColor] : [];

    private static void AddStyleMemberLosses(JsonProperty member, StyleRewrite rewrite, List<string> losses)
    {
        switch (member.Name)
        {
            case "layers" or "sources":
                return;
            case "version" when member.Value.ValueKind == JsonValueKind.Number && member.Value.GetDouble() == 8:
                return;
            case "name" when member.Value.ValueKind == JsonValueKind.String:
                if (!rewrite.StyleNames.Contains(member.Value.GetString()!, StringComparer.Ordinal))
                {
                    losses.Add($"the style name “{member.Value.GetString()}”");
                }

                return;
            case "metadata" when member.Value.ValueKind == JsonValueKind.Object:
                losses.AddRange(member.Value.EnumerateObject()
                    .Where(entry => entry.Name != SymbologyMetadataKey || !IsSimpleSymbology(entry.Value))
                    .Select(entry => $"the style metadata “{entry.Name}”"));
                return;
            default:
                losses.Add($"“{member.Name}” of the style");
                return;
        }
    }

    // The renderer label and marker style, which the server reads back into the renderer of the drawingInfo.
    private static bool IsSimpleSymbology(JsonElement symbology) =>
        symbology.ValueKind == JsonValueKind.Object
        && symbology.EnumerateObject().All(entry => entry.Name == "default"
            && entry.Value.ValueKind == JsonValueKind.Object
            && entry.Value.EnumerateObject().All(detail => detail.Name is "label" or "markerStyle" && detail.Value.ValueKind == JsonValueKind.String));

    private static void AddLayerLosses(JsonElement layer, DrawnLayer drawn, List<string> losses)
    {
        if (Text(layer, "id") != $"{Text(layer, "source")}-{drawn.LayerType}")
        {
            losses.Add($"the layer id “{Text(layer, "id")}”");
        }

        AddLayerMemberLosses(layer, drawn, losses);
        if (drawn == Circle && Paint(layer, "circle-stroke-color") is null && Paint(layer, "circle-stroke-width") is not null)
        {
            losses.Add(DescribeMember(layer, "circle-stroke-width"));
        }
    }

    // The renderer gives sizes in points. A size it shows differently from the stored one would be replaced by it.
    private static IEnumerable<string> FindSizeLosses(JsonElement primary, JsonElement? outline, JsonElement? projected)
    {
        if (projected is not { } symbol)
        {
            return [];
        }

        var symbolOutline = Member(symbol, "outline");
        var width = Pixels(symbol, "width");
        var outlineWidth = symbolOutline is { } shown ? Pixels(shown, "width") : null;
        return new[]
        {
            Text(primary, "type") == Circle.LayerType ? SizeLoss(primary, "circle-radius", Pixels(symbol, "size") / 2) : null,
            Paint(primary, "circle-stroke-color") is not null ? SizeLoss(primary, "circle-stroke-width", outlineWidth) : null,
            Text(primary, "type") == Line.LayerType ? SizeLoss(primary, "line-width", width) : null,
            outline is { } outlineLayer ? SizeLoss(outlineLayer, "line-width", outlineWidth) : null
        }.OfType<string>();
    }

    private static string? SizeLoss(JsonElement layer, string property, double? shownPixels)
    {
        var stored = Paint(layer, property);
        var pixels = stored is { } value ? Number(value) : UnsetSizes[property];
        if (IsSameSize(pixels, shownPixels))
        {
            return null;
        }

        return stored is null ? $"the unset {DescribeMember(layer, property)}" : DescribeMember(layer, property);
    }

    private static double? Pixels(JsonElement symbol, string member) => NumberOrText(symbol, member) * PixelsPerPoint;

    // The server also reads a number written as text.
    private static double? NumberOrText(JsonElement owner, string member) =>
        Text(owner, member) is { } text
            ? double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : null
            : Member(owner, member) is { } value ? Number(value) : null;

    internal static bool IsEmptyFillStyle(string? style) => string.Equals(style, "esriSFSNull", StringComparison.OrdinalIgnoreCase);

    // The server gives an invisible fill the empty style, and stores black for that style whatever its color is.
    private static bool HidesFillColor(JsonElement symbol, double transparency)
    {
        if (Text(symbol, "type") != Fill.SymbolType || Member(symbol, "color") is not { ValueKind: JsonValueKind.Array } color)
        {
            return false;
        }

        var channels = color.EnumerateArray().Select(channel => Number(channel) ?? 0).ToArray();
        var alpha = (channels.Length > 3 ? channels[3] : 255) * (1 - (transparency / 100));
        return (alpha < 0.5 || IsEmptyFillStyle(Text(symbol, "style"))) && channels.Take(3).Any(channel => channel != 0);
    }

    private static void AddOutlineLosses(JsonElement primary, JsonElement? outline, List<string> losses)
    {
        var hasOutlineColor = Paint(primary, "fill-outline-color") is not null;
        if (outline is { } outlineLayer)
        {
            AddLayerMemberLosses(outlineLayer, Line, losses);
            if (hasOutlineColor)
            {
                losses.Add(DescribeMember(primary, "fill-outline-color"));
            }
        }
        else if (hasOutlineColor && Paint(primary, "fill-opacity") is { } opacity && Number(opacity) != 1)
        {
            losses.Add($"the opacity of the outline that “fill-outline-color” of the layer “{Text(primary, "id")}” draws");
        }
    }

    private static void AddLayerMemberLosses(JsonElement layer, DrawnLayer drawn, List<string> losses)
    {
        foreach (var member in layer.EnumerateObject())
        {
            switch (member.Name)
            {
                case "id" or "type" or "source":
                case "source-layer" when member.Value.ValueKind == JsonValueKind.String && member.Value.GetString() == "layer":
                    break;
                case "paint" when member.Value.ValueKind == JsonValueKind.Object:
                    losses.AddRange(member.Value.EnumerateObject()
                        .Where(property => !drawn.Paint.TryGetValue(property.Name, out var isKept) || !isKept(property.Value))
                        .Select(property => DescribeMember(layer, property.Name)));
                    break;
                case "layout" when member.Value.ValueKind == JsonValueKind.Object:
                    losses.AddRange(member.Value.EnumerateObject()
                        .Where(property => property.Name != "visibility" || property.Value.ValueKind != JsonValueKind.String || property.Value.GetString() != "visible")
                        .Select(property => DescribeMember(layer, property.Name)));
                    break;
                default:
                    losses.Add(DescribeMember(layer, member.Name));
                    break;
            }
        }

        if (Text(layer, "source-layer") is null)
        {
            losses.Add($"the look of the layer “{Text(layer, "id")}”, which names no source-layer");
        }

        if (Paint(layer, drawn.ColorProperty) is null)
        {
            losses.Add($"the look of the layer “{Text(layer, "id")}”, which sets no {drawn.ColorProperty}");
        }
    }

    private static List<string> FindSourceLosses(JsonElement style, string? tileSource, StyleRewrite rewrite)
    {
        var losses = new List<string>();
        if (tileSource is not null && !LayerStyleReference.IsTileSource(tileSource))
        {
            losses.Add($"the use of the source “{tileSource}”");
        }

        if (Member(style, "sources") is not { ValueKind: JsonValueKind.Object } sources)
        {
            return losses;
        }

        foreach (var source in sources.EnumerateObject())
        {
            if (source.Name != tileSource || source.Value.ValueKind != JsonValueKind.Object)
            {
                losses.Add($"the source “{source.Name}”");
                continue;
            }

            losses.AddRange(source.Value.EnumerateObject()
                .Where(member => !IsRewrittenSourceMember(member, rewrite))
                .Select(member => $"“{member.Name}” of the source “{source.Name}”"));
        }

        return losses;
    }

    // The server stores zoom 0 to 22 and serves no more than its tile limit, which is 18 unless configured. A catalog
    // style with any other range may hold one its author chose.
    private static bool IsRewrittenSourceMember(JsonProperty member, StyleRewrite rewrite) => member.Name switch
    {
        "type" => member.Value.ValueKind == JsonValueKind.String && member.Value.GetString() == "vector",
        "tiles" => member.Value.ValueKind == JsonValueKind.Array && member.Value.GetArrayLength() == 1,
        "minzoom" => rewrite.RebuildsTileSource || Number(member.Value) == 0,
        "maxzoom" => rewrite.RebuildsTileSource || Number(member.Value) is StoredSourceMaxZoom or ServedSourceMaxZoom,
        _ => false
    };

    private static bool IsOutlineOf(JsonElement candidate, JsonElement fill) =>
        Text(candidate, "type") == Line.LayerType
        && Text(fill, "source") is { } source
        && Text(candidate, "source") == source
        && Text(candidate, "id") == source + OutlineSuffix;

    private static JsonElement? SimpleSymbol(JsonElement drawingInfo) =>
        Member(drawingInfo, "renderer") is { } renderer && Text(renderer, "type") == "simple" ? Member(renderer, "symbol") : null;

    private static string DescribeLayer(JsonElement layer) => Text(layer, "type") is { } type
        ? $"the layer “{Text(layer, "id")}” ({type})"
        : $"the layer “{Text(layer, "id")}”";

    private static string DescribeMember(JsonElement layer, string member) => $"“{member}” of the layer “{Text(layer, "id")}”";

    private static JsonElement? Paint(JsonElement layer, string property) =>
        Member(layer, "paint") is { } paint ? Member(paint, property) : null;

    private static JsonElement? Member(JsonElement owner, string name) =>
        owner.ValueKind == JsonValueKind.Object && owner.TryGetProperty(name, out var member) ? member : null;

    private static string? Text(JsonElement owner, string name) =>
        Member(owner, name) is { ValueKind: JsonValueKind.String } member ? member.GetString() : null;

    private static double? Number(JsonElement value) => value.ValueKind == JsonValueKind.Number ? value.GetDouble() : null;

    private static bool IsLength(JsonElement value) => Number(value) >= 0;

    private static bool IsOpacity(JsonElement value) => Number(value) is >= 0 and <= 1;

    private static bool IsLineStyleDash(JsonElement value) =>
        value.ValueKind == JsonValueKind.Array
        && value.EnumerateArray().Select(Number).ToArray() is var dash
        && LineStyleDashes.Any(known => known.Select(length => (double?)length).SequenceEqual(dash));

    private static bool IsColor(JsonElement value) =>
        value.ValueKind == JsonValueKind.String
        && value.GetString() is { } color
        && (HexColor().IsMatch(color) || IsRgbColor(color) || IsNamedColor(color));

    private static bool IsRgbColor(string color) =>
        RgbColor().Match(color) is { Success: true } match
        && match.Groups["channel"].Captures.All(channel => int.Parse(channel.ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture) <= 255);

    private static bool IsNamedColor(string color) =>
        color.All(char.IsAsciiLetter)
        && Enum.TryParse<KnownColor>(color, ignoreCase: true, out var known)
        && known is >= KnownColor.AliceBlue and <= KnownColor.YellowGreen;

    [GeneratedRegex(@"\A#([0-9a-fA-F]{3,4}|[0-9a-fA-F]{6}|[0-9a-fA-F]{8})\z")]
    private static partial Regex HexColor();

    [GeneratedRegex(@"\Argba?\( *(?<channel>[0-9]{1,3}) *, *(?<channel>[0-9]{1,3}) *, *(?<channel>[0-9]{1,3}) *(, *(0|1|0?\.[0-9]+|1\.0+) *)?\)\z")]
    private static partial Regex RgbColor();
}
