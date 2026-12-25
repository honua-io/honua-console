namespace Honua.Console.Shell.Models;

public enum LayerGeometryKind
{
    Polygon,
    Line,
    Point
}

public enum LayerRendererType
{
    Simple,
    UniqueValue,
    ClassBreaks
}

public sealed record LayerSymbolStyleModel
{
    public string FillColor { get; set; } = "#2563eb";

    public string OutlineColor { get; set; } = "#1e3a8a";

    public int OpacityPercent { get; set; } = 75;

    public double Size { get; set; } = 10;

    public double OutlineWidth { get; set; } = 1.5;

    public string? UnmodeledSymbolType { get; set; }
}

public sealed class LayerUniqueValueRow
{
    public string Value { get; set; } = string.Empty;

    public string Label { get; set; } = string.Empty;

    public LayerSymbolStyleModel Symbol { get; set; } = new();

    public string? SourceJson { get; set; }
}

public sealed class LayerClassBreakRow
{
    public double? MinValue { get; set; }

    public double MaxValue { get; set; } = 100;

    public string Label { get; set; } = string.Empty;

    public LayerSymbolStyleModel Symbol { get; set; } = new();

    public string? SourceJson { get; set; }
}

public sealed record LayerLabelStyleModel
{
    public bool Enabled { get; set; }

    public string FieldName { get; set; } = string.Empty;

    public string TextColor { get; set; } = "#0f172a";

    public double FontSize { get; set; } = 11;

    public bool HaloEnabled { get; set; } = true;

    public string HaloColor { get; set; } = "#ffffff";

    public bool HasCustomExpression { get; set; }
}

public sealed class LayerDrawingStyleModel
{
    public LayerGeometryKind GeometryKind { get; set; } = LayerGeometryKind.Polygon;

    public LayerRendererType RendererType { get; set; } = LayerRendererType.Simple;

    public int TransparencyPercent { get; set; }

    public LayerSymbolStyleModel SimpleSymbol { get; set; } = new();

    public string UniqueValueField { get; set; } = string.Empty;

    // Null when the renderer draws nothing for the values it does not list.
    public LayerSymbolStyleModel? DefaultSymbol { get; set; }

    public string DefaultLabel { get; set; } = "Other";

    public List<LayerUniqueValueRow> UniqueValues { get; set; } = [];

    public string ClassBreaksField { get; set; } = string.Empty;

    // The minimum of the renderer, which the server uses before the one of the first class.
    public double? ClassBreaksMinValue { get; set; }

    public List<LayerClassBreakRow> ClassBreaks { get; set; } = [];

    public bool OffersClassBreaks => RendererType == LayerRendererType.ClassBreaks && UnmodeledRendererType is null;

    // A class without a minimum of its own starts where the class before it ends.
    public double? ClassBreakStart(int index) => index == 0
        ? ClassBreaksMinValue ?? ClassBreaks[0].MinValue
        : ClassBreaks[index].MinValue ?? ClassBreaks[index - 1].MaxValue;

    public LayerLabelStyleModel Labels { get; set; } = new();

    public string? UnmodeledRendererType { get; set; }

    public string? SourceJson { get; set; }
}

public sealed class LayerPopupFieldModel
{
    public string FieldName { get; set; } = string.Empty;

    public string Label { get; set; } = string.Empty;

    public bool Visible { get; set; } = true;

    public string? SourceJson { get; set; }
}

public sealed class LayerPopupStyleModel
{
    public string TitleTemplate { get; set; } = string.Empty;

    public string DescriptionTemplate { get; set; } = string.Empty;

    public List<LayerPopupFieldModel> FieldInfos { get; set; } = [];

    public string? SourceJson { get; set; }
}

public sealed record DrawingInfoParseResult
{
    public required LayerDrawingStyleModel Model { get; init; }

    public bool IsValidJson { get; init; }

    public string? ErrorMessage { get; init; }

    public static DrawingInfoParseResult Valid(LayerDrawingStyleModel model) =>
        new() { Model = model, IsValidJson = true };

    public static DrawingInfoParseResult Invalid(LayerDrawingStyleModel model, string errorMessage) =>
        new() { Model = model, IsValidJson = false, ErrorMessage = errorMessage };
}

public sealed record PopupInfoParseResult
{
    public required LayerPopupStyleModel Model { get; init; }

    public bool IsValidJson { get; init; }

    public string? ErrorMessage { get; init; }

    public static PopupInfoParseResult Valid(LayerPopupStyleModel model) =>
        new() { Model = model, IsValidJson = true };

    public static PopupInfoParseResult Invalid(LayerPopupStyleModel model, string errorMessage) =>
        new() { Model = model, IsValidJson = false, ErrorMessage = errorMessage };
}
