namespace Honua.Console.Shell.Models;

// View models for the Operate resource-presentation style editor
// (/operate/layers/{id}/style, UI-032): per-publication-slot style and popup OVERRIDES on a layer's
// exposures. Distinct from the Studio-scoped style editor (/studio/styles), which authors the
// canonical OGC API styles. The base style read reuses the real /ogc/styles list; the per-slot
// override read/write is server-owned and renders a missing-binding state until that contract lands
// (Console Patterns Charter section 11).

public sealed record OperateLayerStyleBindingState(string Surface, string State, string Contract, string Detail)
{
    public const string MissingBinding = "Missing binding";
    public const string Forbidden = "Forbidden";
    public const string Unsupported = "Unsupported";

    // The server did not answer (timeout or connection failure): temporary, so the page offers Retry.
    public const string Unavailable = "Unavailable";
}

public sealed record OperateLayerStyleOverrideView(
    string ResourceId,
    IReadOnlyList<OperateLayerStyleOverride> Layers,
    OperateLayerStyleBindingState? BindingState = null)
{
    public int? LayerId { get; init; }
    public string? CanonicalResourceId { get; init; }
    public string? GeometryType { get; init; }
}

// PopupInfoJson is the GeoServices popupInfo document and DrawingInfoJson is the drawingInfo renderer. Empty means nothing is stored.
public sealed record OperateLayerStyleOverride(
    string LayerId,
    string ServiceName,
    string LayerName,
    string? StyleIdOverride = null,
    string? PopupTemplateOverride = null,
    string? PopupInfoJson = null,
    string? DrawingInfoJson = null)
{
    // The drawingInfo the server serves while nothing is stored; the builder starts from it.
    public string? ServedDrawingInfoJson { get; init; }

    // Nothing is stored and the served drawing could not be read, so what the layer looks like is not known here.
    public bool DrawingUnread { get; init; }

    public string DrawingBaselineJson =>
        string.IsNullOrWhiteSpace(DrawingInfoJson) ? ServedDrawingInfoJson ?? string.Empty : DrawingInfoJson;
}

// A null PopupInfoJson or DrawingInfoJson is not sent, and a blank one clears the stored document. StyleIdOverride and PopupTemplateOverride are not sent to the server.
public sealed record OperateLayerStyleOverrideEdit(
    string ResourceId,
    string LayerId,
    string? StyleIdOverride = null,
    string? PopupTemplateOverride = null,
    string? PopupInfoJson = null,
    string? DrawingInfoJson = null);

public sealed record OperateLayerStyleOverrideSaveResult(
    bool Succeeded,
    OperateLayerStyleBindingState? BindingState = null)
{
    // Set when the save succeeded but the server's own map rendering will not draw the saved renderer.
    public string? Warning { get; init; }

    // Set when the drawing that was sent with the popup failed.
    public bool PopupSaved { get; init; }

    public static OperateLayerStyleOverrideSaveResult Blocked(OperateLayerStyleBindingState state) =>
        new(Succeeded: false, state);
}
