using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Honua.Console.Shell.Models;

// The server keeps a layer's own style under "style-layer-{layer id}" and under the layer's resource id, and always
// stores it with the tile source "layer-{layer id}". The resource id differs from the one Console uses for the layer.
public static partial class LayerStyleReference
{
    public static bool IsMirroredStyle(string styleId) => MirroredStyle().IsMatch(styleId);

    public static int? FindLayerId(string styleId, string storedStyleJson)
    {
        if (MirroredStyle().Match(styleId) is { Success: true } mirrored)
        {
            return ParseLayerId(mirrored);
        }

        var layerIds = TileSourceNames(storedStyleJson)
            .Select(name => TileSource().Match(name))
            .Where(match => match.Success)
            .Select(ParseLayerId)
            .ToArray();
        return layerIds.Length == 1
            ? layerIds[0]
            : layerIds.SingleOrDefault(layerId => layerId is not null && styleId.EndsWith($"-{layerId}", StringComparison.Ordinal));
    }

    public static bool IsTileSource(string sourceName) => TileSource().IsMatch(sourceName);

    private static string[] TileSourceNames(string storedStyleJson)
    {
        try
        {
            using var style = JsonDocument.Parse(storedStyleJson);
            return style.RootElement.ValueKind == JsonValueKind.Object
                && style.RootElement.TryGetProperty("sources", out var sources)
                && sources.ValueKind == JsonValueKind.Object
                    ? sources.EnumerateObject().Select(source => source.Name).Distinct(StringComparer.Ordinal).ToArray()
                    : [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static int? ParseLayerId(Match match) =>
        int.TryParse(match.Groups["id"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var layerId) ? layerId : null;

    [GeneratedRegex(@"\Astyle-layer-(?<id>[0-9]+)\z")]
    private static partial Regex MirroredStyle();

    [GeneratedRegex(@"\Alayer-(?<id>0|[1-9][0-9]*)\z")]
    private static partial Regex TileSource();
}
