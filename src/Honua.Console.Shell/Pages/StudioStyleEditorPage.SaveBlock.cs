using System.Globalization;
using System.Text.Json;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Pages;

public partial class StudioStyleEditorPage
{
    private const string RetryStep = "Your edits are kept here. Try again, or reload the style.";

    private const string UncheckedDrawing = "Saving this style would remove any drawing settings the layer has of its own, and Console could not check whether it has any. Nothing was saved.";

    private StyleSaveBlock? _saveBlock;

    private sealed record StyleSaveBlock(string Reason, string NextStep)
    {
        public IReadOnlyList<string> Losses { get; init; } = [];

        public string? LayerReference { get; init; }
    }

    private async Task<StyleSaveBlock?> FindSaveBlockAsync(Review review, string submitted, IReadOnlyList<HonuaSharedStyleAssociation> associations)
    {
        var isLayerStyle = LayerStyleReference.IsMirroredStyle(review.StyleId) || associations.Any(association => association.ResourceId == review.StyleId);
        if (!isLayerStyle && review.Mode == HonuaOgcStyleEncoding.MapLibre)
        {
            return null;
        }

        var stored = await StyleData.GetStylesheetBoundAsync(review.StyleId, HonuaOgcStyleEncoding.MapLibre, review.Authority);
        if (FindReadBlock(stored, review) is { } readBlock)
        {
            return readBlock;
        }

        var storedStyle = stored.Data!.Content;
        if (isLayerStyle && await FindLayerDrawingBlockAsync(LayerStyleReference.FindLayerId(review.StyleId, storedStyle)) is { } drawingBlock)
        {
            return drawingBlock;
        }

        if (review.Mode == HonuaOgcStyleEncoding.MapLibre)
        {
            return null;
        }

        var rewrite = isLayerStyle ? RewriteOfLayerStyle(review.StyleId, associations) : new StyleRewrite([review.StyleId]);
        return await FindRendererModeBlockAsync(review, storedStyle, rewrite) ?? FindNextEditBlock(submitted);
    }

    private static StyleSaveBlock? FindReadBlock(HonuaAdminEndpointResult<HonuaOgcStylesheet> read, Review review)
    {
        if (read.Data is not { } style)
        {
            return new($"Console could not read the stored style to check what this save would remove. Nothing was saved. {read.Issue?.Detail}", RetryStep);
        }

        return style.EntityTag == review.EntityTag
            ? null
            : new("The stored style changed after it was loaded here. Nothing was saved.", "Your edits are kept here. Reload to review the current style.");
    }

    private static StyleRewrite RewriteOfLayerStyle(string styleId, IReadOnlyList<HonuaSharedStyleAssociation> associations)
    {
        var named = associations.Where(association => association.ResourceId == styleId).ToArray();
        return new((named.Length > 0 ? named : associations).Select(association => association.Name).ToArray()) { RebuildsTileSource = true };
    }

    // The server draws a layer from its own drawing settings before its style, so a style save removes them. Writing
    // them back afterwards would hide the style that was just saved.
    private async Task<StyleSaveBlock?> FindLayerDrawingBlockAsync(int? layerId)
    {
        if (layerId is not { } id || Services.GetService<IHonuaAdminOperateClient>() is not { } admin)
        {
            return new(UncheckedDrawing, RetryStep);
        }

        var drawing = await admin.GetLayerDrawingInfoAsync(id);
        if (drawing.Data is not { } settings)
        {
            return new($"{UncheckedDrawing} {drawing.Issue?.Detail}", RetryStep);
        }

        return settings.Document is not { ValueKind: not (JsonValueKind.Null or JsonValueKind.Undefined) } document
            ? null
            : new(
                "This layer has drawing settings of its own, and saving its style would remove them. Nothing was saved. These settings would be lost:",
                "To change how the layer is drawn, edit those settings on the layer's style page. To use this style instead, open Advanced JSON on that page, clear Drawing info and save; then reload this style. Your edits are kept here until you leave or reload.")
            {
                Losses = DescribeDrawingSettings(document),
                LayerReference = id.ToString(CultureInfo.InvariantCulture)
            };
    }

    private static string[] DescribeDrawingSettings(JsonElement drawing) => drawing.ValueKind == JsonValueKind.Object
        ? drawing.EnumerateObject().Select(member => DescribeDrawingSetting(member.Name)).ToArray()
        : ["drawing settings that Console cannot read"];

    private static string DescribeDrawingSetting(string member) => member switch
    {
        "renderer" => "the renderer, with its symbols, classes and labels for the legend",
        "labelingInfo" => "the map labels",
        "transparency" => "the layer transparency",
        _ => $"“{member}”"
    };

    private async Task<StyleSaveBlock?> FindRendererModeBlockAsync(Review review, string storedStyle, StyleRewrite rewrite)
    {
        var projected = await StyleData.GetStylesheetBoundAsync(review.StyleId, HonuaOgcStyleEncoding.Esri, review.Authority);
        if (FindReadBlock(projected, review) is { } readBlock)
        {
            return readBlock;
        }

        var losses = StyleRendererCoverage.FindLosses(storedStyle, projected.Data!.Content, rewrite);
        return losses.Count == 0
            ? null
            : new(
                "The GeoServices renderer mode replaces the whole stored style. These parts would be lost, or Console cannot confirm that they would be kept. Nothing was saved.",
                "To change this style without losing them, discard your edits, set Edit mode to MapLibre JSON and make the change there.")
            {
                Losses = losses
            };
    }

    private static StyleSaveBlock? FindNextEditBlock(string submitted)
    {
        var losses = StyleRendererCoverage.FindLossesOfNextEdit(submitted);
        return losses.Count == 0
            ? null
            : new(
                "The GeoServices renderer mode could save this style, but could not edit it again. These parts would be lost at the next save, or Console cannot confirm that they would be kept. Nothing was saved.",
                "Change or remove these parts to save here. To store classes, labels or another line width, discard your edits, set Edit mode to MapLibre JSON and make the change there.")
            {
                Losses = losses
            };
    }
}
