using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Honua.Console.Shell.Models;

internal static class LayerStyleColorHelper
{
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

        return normalized.Contains("line", StringComparison.Ordinal)
            ? LayerGeometryKind.Line
            : LayerGeometryKind.Polygon;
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

    public static (int R, int G, int B, int A) HexToRgba(string? hex, int opacityPercent)
    {
        var clean = (hex ?? string.Empty).Trim().TrimStart('#');
        var (r, g, b) = ParseRgbHex(clean);
        var alpha = (int)Math.Round(Math.Clamp(opacityPercent, 0, 100) * 2.55);
        return (r, g, b, alpha);
    }

    public static (string Hex, int OpacityPercent) RgbaChannelsToHex(IReadOnlyList<int> channels)
    {
        var r = Math.Clamp(channels[0], 0, 255);
        var g = Math.Clamp(channels[1], 0, 255);
        var b = Math.Clamp(channels[2], 0, 255);
        var a = channels.Count >= 4 ? Math.Clamp(channels[3], 0, 255) : 255;
        var hex = string.Create(CultureInfo.InvariantCulture, $"#{r:x2}{g:x2}{b:x2}");
        var opacity = Math.Clamp((int)Math.Round(a / 2.55), 0, 100);
        return (hex, opacity);
    }

    public static JsonArray BuildRgbaNode(string hex, int opacityPercent)
    {
        var (r, g, b, a) = HexToRgba(hex, opacityPercent);
        return new JsonArray { r, g, b, a };
    }

    // The stored alpha is kept to the digit: a percentage cannot hold every alpha.
    public static JsonArray WithHex(JsonNode? stored, string hex, int shownOpacityPercent)
    {
        var color = BuildRgbaNode(hex, shownOpacityPercent);
        if (stored is not JsonArray { Count: >= 3 } channels)
        {
            return color;
        }

        color.RemoveAt(3);
        foreach (var kept in channels.Skip(3))
        {
            color.Add(kept?.DeepClone());
        }

        return color;
    }

    public static JsonArray WithOpacity(JsonNode? stored, string shownHex, int opacityPercent)
    {
        var color = BuildRgbaNode(shownHex, opacityPercent);
        for (var channel = 0; stored is JsonArray { Count: >= 3 } channels && channel < 3; channel++)
        {
            color[channel] = channels[channel]?.DeepClone();
        }

        return color;
    }

    public static (string Hex, int OpacityPercent) ParseRgbaColor(
        JsonElement element,
        string fallbackHex,
        int fallbackOpacity)
    {
        if (element.ValueKind == JsonValueKind.String && element.GetString() is { } s && s.StartsWith('#'))
        {
            return (s, fallbackOpacity);
        }

        if (element.ValueKind != JsonValueKind.Array)
        {
            return (fallbackHex, fallbackOpacity);
        }

        var channels = ReadIntChannels(element);
        return channels.Count >= 3
            ? RgbaChannelsToHex(channels)
            : (fallbackHex, fallbackOpacity);
    }

    public static JsonObject ParseBaseObject(string? sourceJson)
    {
        if (string.IsNullOrWhiteSpace(sourceJson))
        {
            return new JsonObject();
        }

        try
        {
            return JsonNode.Parse(sourceJson) as JsonObject ?? new JsonObject();
        }
        catch (JsonException)
        {
            return new JsonObject();
        }
    }

    public static string? GetStringOrNull(JsonElement obj, string propertyName) =>
        obj.TryGetProperty(propertyName, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;

    public static double? GetDoubleOrNull(JsonElement obj, string propertyName) =>
        obj.TryGetProperty(propertyName, out var prop)
        && prop.ValueKind == JsonValueKind.Number
        && prop.TryGetDouble(out var value)
            ? value
            : null;

    public static string ReadScalarAsString(JsonElement obj, string propertyName)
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

    private static List<int> ReadIntChannels(JsonElement array)
    {
        var channels = new List<int>(4);
        foreach (var item in array.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Number && item.TryGetInt32(out var channel))
            {
                channels.Add(channel);
            }
        }

        return channels;
    }

    private static (int R, int G, int B) ParseRgbHex(string clean)
    {
        if (clean.Length == 3
            && TryHexByte(new string(clean[0], 2)) is { } r3
            && TryHexByte(new string(clean[1], 2)) is { } g3
            && TryHexByte(new string(clean[2], 2)) is { } b3)
        {
            return (r3, g3, b3);
        }

        if (clean.Length >= 6
            && TryHexByte(clean[..2]) is { } r6
            && TryHexByte(clean[2..4]) is { } g6
            && TryHexByte(clean[4..6]) is { } b6)
        {
            return (r6, g6, b6);
        }

        return (37, 99, 235);
    }

    private static int? TryHexByte(string hex) =>
        int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;
}
