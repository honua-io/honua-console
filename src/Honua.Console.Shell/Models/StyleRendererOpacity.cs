using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Honua.Console.Shell.Models;

// The server rounds an opacity down when it converts a stored color to a renderer, so sending the converted value back
// makes the color a little more transparent with every save.
public static partial class StyleRendererOpacity
{
    // For a stored style that StyleRendererCoverage finds no losses in: one layer, or a fill and its outline.
    public static string WithStoredOpacity(string submittedJson, string projectedJson, string storedStyleJson)
    {
        try
        {
            var layers = JsonNode.Parse(storedStyleJson)!["layers"]!.AsArray();
            var submitted = JsonNode.Parse(submittedJson);
            var projected = JsonNode.Parse(projectedJson);
            var corrected = false;
            foreach (var (path, alpha) in StoredAlphas(layers))
            {
                corrected |= Correct(ColorAt(submitted, path), ColorAt(projected, path), alpha);
            }

            return corrected ? submitted!.ToJsonString(LayerStyleDrawingCodec.WriteOptions) : submittedJson;
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or ArgumentException)
        {
            return submittedJson;
        }
    }

    private static bool Correct(JsonArray? submitted, JsonArray? projected, int alpha)
    {
        if (submitted is not { Count: 4 } || projected is not { Count: 4 }
            || !JsonNode.DeepEquals(submitted[3], projected[3])
            || JsonNode.DeepEquals(submitted[3], JsonValue.Create(alpha)))
        {
            return false;
        }

        submitted[3] = alpha;
        return true;
    }

    private static IEnumerable<(string[] Path, int Alpha)> StoredAlphas(JsonArray layers)
    {
        string[] symbolColor = ["symbol", "color"];
        string[] outlineColor = ["symbol", "outline", "color"];
        var paint = layers[0]!["paint"]!;
        var type = (string)layers[0]!["type"]!;
        var candidates = new[]
        {
            (symbolColor, Alpha(paint, $"{type}-color", $"{type}-opacity")),
            (outlineColor, type switch
            {
                "circle" => Alpha(paint, "circle-stroke-color", "circle-stroke-opacity"),
                "fill" when layers.Count > 1 => Alpha(layers[1]!["paint"]!, "line-color", "line-opacity"),
                "fill" => Alpha(paint, "fill-outline-color", null),
                _ => null
            })
        };
        return candidates.Where(candidate => candidate.Item2 is not null).Select(candidate => (candidate.Item1, candidate.Item2!.Value));
    }

    private static int? Alpha(JsonNode paint, string colorProperty, string? opacityProperty)
    {
        if ((string?)paint[colorProperty] is not { } color || RgbaAlpha().Match(color) is not { Success: true } rgba)
        {
            return null;
        }

        var alpha = Math.Round(double.Parse(rgba.Groups["alpha"].ValueSpan, NumberStyles.Float, CultureInfo.InvariantCulture) * 255, MidpointRounding.AwayFromZero);
        var opacity = opacityProperty is not null && paint[opacityProperty] is { } value ? value.GetValue<double>() : 1;
        return (int)Math.Round(alpha * opacity, MidpointRounding.AwayFromZero);
    }

    private static JsonArray? ColorAt(JsonNode? drawingInfo, string[] path) =>
        path.Aggregate((drawingInfo as JsonObject)?["renderer"], (node, member) => (node as JsonObject)?[member]) as JsonArray;

    [GeneratedRegex(@"\Argba?\((?:[^,]*,){3} *(?<alpha>[0-9.]+) *\)\z")]
    private static partial Regex RgbaAlpha();
}
