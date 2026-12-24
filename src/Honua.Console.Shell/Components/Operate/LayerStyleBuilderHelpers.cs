using System.Globalization;
using Honua.Console.Shell.Models;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

namespace Honua.Console.Shell.Components.Operate;

public sealed class LayerStyleDraft
{
    public string RawPopupJson { get; set; } = string.Empty;

    public string RawDrawingJson { get; set; } = string.Empty;

    public LayerDrawingStyleModel Drawing { get; set; } = new();

    public LayerStyleDrawingMemory DrawingMemory { get; set; } = new();

    public LayerPopupStyleModel Popup { get; set; } = new();

    public string? DrawingJsonError { get; set; }

    public string? PopupJsonError { get; set; }
}

internal static class LayerStyleBuilderHelpers
{
    public static RenderFragment RenderSymbolPreviewSvg(
        LayerDrawingStyleModel drawing,
        LayerSymbolStyleModel symbol,
        int boxSize) => builder =>
    {
        var layerOpacity = Math.Clamp((100 - drawing.TransparencyPercent) / 100.0, 0.0, 1.0);
        var sizeStr = boxSize.ToString(CultureInfo.InvariantCulture);

        builder.OpenElement(0, "svg");
        builder.AddAttribute(1, "class", "layer-style-preview-svg");
        builder.AddAttribute(2, "width", sizeStr);
        builder.AddAttribute(3, "height", sizeStr);
        builder.AddAttribute(4, "viewBox", "0 0 80 80");
        builder.AddAttribute(5, "aria-hidden", "true");
        builder.AddAttribute(6, "data-style-preview-svg", drawing.GeometryKind.ToString().ToLowerInvariant());

        builder.OpenElement(7, "g");
        builder.AddAttribute(8, "opacity", layerOpacity.ToString("0.##", CultureInfo.InvariantCulture));
        RenderGeometryShape(builder, drawing.GeometryKind, symbol);
        builder.CloseElement();
        builder.CloseElement();
    };

    public static string GeometryLabel(LayerGeometryKind kind) => kind switch
    {
        LayerGeometryKind.Point => "Point",
        LayerGeometryKind.Line => "Line",
        _ => "Polygon"
    };

    public static string FieldDisplay(ConsoleLayerField field) =>
        string.IsNullOrWhiteSpace(field.Alias) || string.Equals(field.Alias, field.Name, StringComparison.Ordinal)
            ? field.Name
            : $"{field.Alias} ({field.Name})";

    public static string NormalizeHex(string? raw, string fallback)
    {
        if (string.IsNullOrWhiteSpace(raw)) return fallback;
        var trimmed = raw.Trim();
        if (!trimmed.StartsWith('#')) trimmed = "#" + trimmed;
        return trimmed.Length is 4 or 7 ? trimmed.ToLowerInvariant() : fallback;
    }

    public static int ParsePercent(string? raw, int fallback) =>
        int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? Math.Clamp(parsed, 0, 100)
            : fallback;

    public static double ParseMarkerSize(string? raw, double fallback) =>
        Math.Clamp(ParseDouble(raw, fallback), 2, 64);

    public static double ParseOutlineWidth(string? raw, double fallback) =>
        Math.Clamp(ParseDouble(raw, fallback), 0, 24);

    public static double ParseFontSize(string? raw, double fallback) =>
        Math.Clamp(ParseDouble(raw, fallback), 6, 48);

    public static double ParseDouble(string? raw, double fallback) =>
        double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) && double.IsFinite(parsed)
            ? parsed
            : fallback;

    public static string FormatNum(double value) =>
        value.ToString("0.##", CultureInfo.InvariantCulture);

    public static string StateKind(string state) => state switch
    {
        OperateLayerStyleBindingState.Forbidden => "forbidden",
        OperateLayerStyleBindingState.Unsupported => "unsupported",
        OperateLayerStyleBindingState.Unavailable => "error",
        _ => "missing"
    };

    // An unanswered save may still have been applied; saving the same documents again is safe.
    public static string SaveStateTitle(string state) => state == OperateLayerStyleBindingState.Unavailable
        ? "Override could not be confirmed; it may have been applied, so save again to confirm"
        : "Override save is not bound";

    public static string StateTitle(string state) => state == OperateLayerStyleBindingState.Unavailable
        ? "Layer overrides could not be loaded"
        : "Layer overrides are not available";

    private static void RenderGeometryShape(
        RenderTreeBuilder builder,
        LayerGeometryKind geometryKind,
        LayerSymbolStyleModel symbol)
    {
        switch (geometryKind)
        {
            case LayerGeometryKind.Point:
                RenderPointShape(builder, symbol);
                break;
            case LayerGeometryKind.Line:
                RenderLineShape(builder, symbol);
                break;
            default:
                RenderPolygonShape(builder, symbol);
                break;
        }
    }

    private static void RenderPointShape(RenderTreeBuilder builder, LayerSymbolStyleModel symbol)
    {
        var fillOpacity = Math.Clamp(symbol.OpacityPercent / 100.0, 0.0, 1.0);
        var strokeWidth = Math.Clamp(symbol.OutlineWidth, 0, 12);
        var radius = Math.Clamp(symbol.Size, 4, 28);

        builder.OpenElement(9, "circle");
        builder.AddAttribute(10, "cx", "40");
        builder.AddAttribute(11, "cy", "40");
        builder.AddAttribute(12, "r", radius.ToString("0.##", CultureInfo.InvariantCulture));
        builder.AddAttribute(13, "fill", symbol.FillColor);
        builder.AddAttribute(14, "fill-opacity", fillOpacity.ToString("0.##", CultureInfo.InvariantCulture));
        builder.AddAttribute(15, "stroke", symbol.OutlineColor);
        builder.AddAttribute(16, "stroke-width", strokeWidth.ToString("0.##", CultureInfo.InvariantCulture));
        builder.CloseElement();
    }

    private static void RenderLineShape(RenderTreeBuilder builder, LayerSymbolStyleModel symbol)
    {
        var fillOpacity = Math.Clamp(symbol.OpacityPercent / 100.0, 0.0, 1.0);
        var strokeWidth = Math.Max(1.0, Math.Clamp(symbol.OutlineWidth, 0, 12));

        builder.OpenElement(17, "polyline");
        builder.AddAttribute(18, "points", "10,60 32,34 50,46 70,18");
        builder.AddAttribute(19, "fill", "none");
        builder.AddAttribute(20, "stroke", symbol.FillColor);
        builder.AddAttribute(21, "stroke-opacity", fillOpacity.ToString("0.##", CultureInfo.InvariantCulture));
        builder.AddAttribute(22, "stroke-width", strokeWidth.ToString("0.##", CultureInfo.InvariantCulture));
        builder.AddAttribute(23, "stroke-linecap", "round");
        builder.AddAttribute(24, "stroke-linejoin", "round");
        builder.CloseElement();
    }

    private static void RenderPolygonShape(RenderTreeBuilder builder, LayerSymbolStyleModel symbol)
    {
        var fillOpacity = Math.Clamp(symbol.OpacityPercent / 100.0, 0.0, 1.0);
        var strokeWidth = Math.Clamp(symbol.OutlineWidth, 0, 12);

        builder.OpenElement(25, "polygon");
        builder.AddAttribute(26, "points", "14,22 52,14 68,36 58,66 18,58");
        builder.AddAttribute(27, "fill", symbol.FillColor);
        builder.AddAttribute(28, "fill-opacity", fillOpacity.ToString("0.##", CultureInfo.InvariantCulture));
        builder.AddAttribute(29, "stroke", symbol.OutlineColor);
        builder.AddAttribute(30, "stroke-width", strokeWidth.ToString("0.##", CultureInfo.InvariantCulture));
        builder.AddAttribute(31, "stroke-linejoin", "round");
        builder.CloseElement();
    }
}
