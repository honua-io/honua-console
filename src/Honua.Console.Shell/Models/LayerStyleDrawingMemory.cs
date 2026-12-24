using System.Text.Json.Nodes;

namespace Honua.Console.Shell.Models;

// The parts of a drawing that the builder can turn off, exactly as they were last written, so that turning them on again
// brings back the members the builder does not show.
public sealed class LayerStyleDrawingMemory
{
    private const string RendererMember = "renderer";
    private const string LabelsMember = "labelingInfo";
    private const string DefaultSymbolMember = "defaultSymbol";

    private static readonly string[] HaloMembers = ["haloColor", "haloSize"];

    private readonly Dictionary<LayerRendererType, JsonNode> _renderers = [];
    private readonly Dictionary<LayerRendererType, JsonObject> _defaultSymbols = [];
    private JsonNode? _labels;
    private JsonObject? _halo;

    // The renderer that the latest switch replaced with a new one. Null after a switch that brought an earlier one back.
    public JsonObject? ReplacedRenderer { get; private set; }

    public bool ReplacedRendererHasControls => ReplacedRenderer is not { } replaced
        || LayerStyleDrawingCodec.ReadText(replaced, "type") is not { Length: > 0 }
        || Enum.GetValues<LayerRendererType>().Any(type => IsOfType(replaced, type));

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
            if (renderer[DefaultSymbolMember] is JsonObject) _defaultSymbols[ChoiceFor(renderer)] = LayerStyleDrawingCodec.CopyMembers(renderer, LayerStyleDrawingCodec.DefaultSymbolMembers);
        }

        if (drawing[LabelsMember] is JsonArray { Count: > 0 } labels && labels[0] is JsonObject first)
        {
            _labels = labels.DeepClone();
            if (first["symbol"] is JsonObject symbol && LayerStyleLabelCodec.ReadLabels(drawing).HaloEnabled) _halo = LayerStyleDrawingCodec.CopyMembers(symbol, HaloMembers);
        }
    }

    public void MarkReplaced(string? drawingInfoJson) =>
        ReplacedRenderer = LayerStyleColorHelper.ParseBaseObject(drawingInfoJson)[RendererMember]?.DeepClone() as JsonObject;

    public void ForgetReplaced() => ReplacedRenderer = null;

    public string? RestoreReplaced(string? drawingInfoJson) =>
        ReplacedRenderer is { } renderer ? With(drawingInfoJson, RendererMember, renderer) : null;

    public string? RestoreRenderer(string? drawingInfoJson, LayerRendererType type) =>
        _renderers.TryGetValue(type, out var renderer)
            ? With(drawingInfoJson, RendererMember, renderer)
            : null;

    public string? RestoreLabels(string? drawingInfoJson) =>
        _labels is null ? null : With(drawingInfoJson, LabelsMember, _labels);

    public string? RestoreDefaultSymbol(string? drawingInfoJson)
    {
        var drawing = LayerStyleColorHelper.ParseBaseObject(drawingInfoJson);
        return drawing[RendererMember] is JsonObject renderer && _defaultSymbols.TryGetValue(ChoiceFor(renderer), out var symbol)
            ? With(drawing, renderer, symbol)
            : null;
    }

    public string? RestoreHalo(string? drawingInfoJson)
    {
        var drawing = LayerStyleColorHelper.ParseBaseObject(drawingInfoJson);
        return _halo is { } halo && drawing[LabelsMember] is JsonArray { Count: > 0 } labels && labels[0]?["symbol"] is JsonObject symbol
            ? With(drawing, symbol, halo)
            : null;
    }

    private static string With(string? drawingInfoJson, string member, JsonNode value)
    {
        var drawing = LayerStyleColorHelper.ParseBaseObject(drawingInfoJson);
        return With(drawing, drawing, new JsonObject { [member] = value.DeepClone() });
    }

    private static string With(JsonObject drawing, JsonObject part, JsonObject members)
    {
        foreach (var (name, value) in members)
        {
            part[name] = value?.DeepClone();
        }

        return drawing.ToJsonString(LayerStyleDrawingCodec.WriteOptions);
    }

    // The builder shows every renderer it has no editor for under the single symbol choice.
    private static LayerRendererType ChoiceFor(JsonObject renderer) =>
        Enum.GetValues<LayerRendererType>().FirstOrDefault(type => IsOfType(renderer, type), LayerRendererType.Simple);

    private static bool IsOfType(JsonObject renderer, LayerRendererType type) =>
        LayerStyleDrawingCodec.MatchesType(renderer, LayerStyleDrawingCodec.RendererTypeName(type));
}
