using System.Text.Json.Nodes;

namespace Honua.Console.Shell.Models;

// The last renderer under each renderer choice and the last label classes a draft held, exactly as they were written, so that
// choosing them again brings back the members the builder does not show.
public sealed class LayerStyleDrawingMemory
{
    private const string RendererMember = "renderer";
    private const string LabelsMember = "labelingInfo";

    private readonly Dictionary<LayerRendererType, JsonNode> _renderers = [];
    private JsonNode? _labels;

    public void Remember(string? drawingInfoJson)
    {
        var drawing = LayerStyleColorHelper.ParseBaseObject(drawingInfoJson);
        try
        {
            Remember(drawing);
        }
        catch (ArgumentException)
        {
            // JsonObject cannot read text that names a member twice. The user must still be able to correct that text.
        }
    }

    private void Remember(JsonObject drawing)
    {
        if (drawing[RendererMember] is JsonObject renderer)
        {
            _renderers[ChoiceFor(renderer)] = renderer.DeepClone();
        }

        if (drawing[LabelsMember] is JsonArray { Count: > 0 } labels && labels[0] is JsonObject)
        {
            _labels = labels.DeepClone();
        }
    }

    public string? RestoreRenderer(string? drawingInfoJson, LayerRendererType type) =>
        _renderers.TryGetValue(type, out var renderer)
            ? With(drawingInfoJson, RendererMember, renderer)
            : null;

    public string? RestoreLabels(string? drawingInfoJson) =>
        _labels is null ? null : With(drawingInfoJson, LabelsMember, _labels);

    private static string With(string? drawingInfoJson, string member, JsonNode value)
    {
        var drawing = LayerStyleColorHelper.ParseBaseObject(drawingInfoJson);
        drawing[member] = value.DeepClone();
        return drawing.ToJsonString(LayerStyleDrawingCodec.WriteOptions);
    }

    // The builder shows every renderer it has no editor for under the single symbol choice.
    private static LayerRendererType ChoiceFor(JsonObject renderer) =>
        Enum.GetValues<LayerRendererType>().FirstOrDefault(
            type => LayerStyleDrawingCodec.MatchesType(renderer, LayerStyleDrawingCodec.RendererTypeName(type)),
            LayerRendererType.Simple);
}
