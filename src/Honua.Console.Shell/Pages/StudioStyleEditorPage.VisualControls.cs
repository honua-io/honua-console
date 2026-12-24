using System.Globalization;
using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Pages;

public partial class StudioStyleEditorPage
{
    private sealed record StylePreset(string Id, string Label)
    {
        public required string Fill { get; init; }
        public required string Stroke { get; init; }
        public required string Opacity { get; init; }
        public required string StrokeWidth { get; init; }
    }

    private static readonly StylePreset[] StylePresets =
    [
        new("ocean", "Ocean Blue") { Fill = "#2563eb", Stroke = "#1e3a8a", Opacity = "0.65", StrokeWidth = "1.5" },
        new("forest", "Forest Green") { Fill = "#0f766e", Stroke = "#134e4a", Opacity = "0.7", StrokeWidth = "1.5" },
        new("amber", "Amber Highlight") { Fill = "#d97706", Stroke = "#78350f", Opacity = "0.75", StrokeWidth = "2" },
        new("slate", "Slate Neutral") { Fill = "#475569", Stroke = "#1e293b", Opacity = "0.6", StrokeWidth = "1" },
        new("coral", "Coral Alert") { Fill = "#dc2626", Stroke = "#7f1d1d", Opacity = "0.75", StrokeWidth = "2" }
    ];

    private static string OpacityLabel(StyleControlState opacity) => opacity.Value is { } value
        ? string.Create(CultureInfo.InvariantCulture, $"Opacity ({double.Parse(value, CultureInfo.InvariantCulture) * 100:0}%)")
        : "Opacity";

    private void ApplyPreset(StylePreset preset) => ApplyVisualValues(new()
    {
        [StyleVisualControl.Fill] = preset.Fill,
        [StyleVisualControl.Stroke] = preset.Stroke,
        [StyleVisualControl.Opacity] = preset.Opacity,
        [StyleVisualControl.StrokeWidth] = preset.StrokeWidth
    });

    private void ChangeVisual(StyleVisualControl control, string? value) => ApplyVisualValues(new() { [control] = value });

    private void ApplyVisualValues(Dictionary<StyleVisualControl, string?> values)
    {
        if (StyleVisualControls.Read(_content, _mode).Apply(values) is not { } changed)
        {
            return;
        }

        _content = changed;
        MarkDirty();
    }
}
