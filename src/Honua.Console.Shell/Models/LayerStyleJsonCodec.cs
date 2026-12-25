namespace Honua.Console.Shell.Models;

public static class LayerStyleJsonCodec
{
    public static string PaletteColor(int index) => LayerStyleColorHelper.PaletteColor(index);

    public static LayerGeometryKind ClassifyGeometry(string? geometryType) =>
        LayerStyleColorHelper.ClassifyGeometry(geometryType);

    public static bool IsGeometryField(ConsoleLayerField field) =>
        LayerStyleColorHelper.IsGeometryField(field);

    public static bool IsAttributeField(ConsoleLayerField field) =>
        LayerStyleColorHelper.IsAttributeField(field);

    public static bool IsNumericField(ConsoleLayerField field) =>
        LayerStyleColorHelper.IsNumericField(field);

    public static LayerSymbolStyleModel CreateDefaultSymbol(LayerGeometryKind geometryKind, string fillColor) =>
        LayerStyleSymbolCodec.CreateDefaultSymbol(geometryKind, fillColor);

    public static LayerSymbolStyleModel CreateSymbolForMissing(LayerGeometryKind geometryKind) =>
        LayerStyleSymbolCodec.CreateSymbolForMissing(geometryKind);

    public static LayerSymbolStyleModel CreateSymbolForOtherValues(LayerGeometryKind geometryKind) =>
        LayerStyleDrawingCodec.CreateSymbolForOtherValues(geometryKind);

    public static string RangeLabel(double? min, double max) => LayerStyleDrawingCodec.RangeLabel(min, max);

    public static (int R, int G, int B, int A) HexToRgba(string? hex, int opacityPercent) =>
        LayerStyleColorHelper.HexToRgba(hex, opacityPercent);

    public static LayerDrawingStyleModel CreateDefaultDrawing(
        LayerGeometryKind geometryKind,
        IReadOnlyList<ConsoleLayerField>? fields = null) =>
        LayerStyleDrawingCodec.CreateDefaultDrawing(geometryKind, fields);

    public static DrawingInfoParseResult ParseDrawingInfo(
        string? json,
        string? geometryType = null,
        IReadOnlyList<ConsoleLayerField>? fields = null) =>
        LayerStyleDrawingCodec.ParseDrawingInfo(json, geometryType, fields);

    public static string SerializeDrawingInfo(LayerDrawingStyleModel model) =>
        LayerStyleDrawingCodec.SerializeDrawingInfo(model);

    public static PopupInfoParseResult ParsePopupInfo(
        string? json,
        IReadOnlyList<ConsoleLayerField>? fields = null) =>
        LayerStylePopupCodec.ParsePopupInfo(json, fields);

    public static string SerializePopupInfo(LayerPopupStyleModel model) =>
        LayerStylePopupCodec.SerializePopupInfo(model);
}
