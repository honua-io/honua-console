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

    // The document to send, or the reason why nothing is sent.
    private sealed record StyleSaveCheck(string Document, StyleSaveBlock? Block)
    {
        public static implicit operator StyleSaveCheck(StyleSaveBlock block) => new(string.Empty, block);
    }

    private async Task<StyleSaveCheck> CheckSaveAsync(Review review, string submitted, IReadOnlyList<HonuaSharedStyleAssociation> associations)
    {
        var isLayerStyle = LayerStyleReference.IsMirroredStyle(review.StyleId) || associations.Any(association => association.ResourceId == review.StyleId);
        if (!isLayerStyle && review.Mode == HonuaOgcStyleEncoding.MapLibre)
        {
            return CheckCatalogStyleSave(submitted);
        }

        var served = await StyleData.GetStylesheetBoundAsync(review.StyleId, HonuaOgcStyleEncoding.MapLibre, review.Authority);
        if (FindReadBlock(served, review) is { } readBlock)
        {
            return readBlock;
        }

        var servedStyle = served.Data!.Content;
        if (!isLayerStyle)
        {
            return await CheckRendererSaveAsync(review, new(submitted, servedStyle, new([review.StyleId])));
        }

        var layerId = LayerStyleReference.FindLayerId(review.StyleId, servedStyle);
        if (await FindLayerDrawingBlockAsync(layerId) is { } drawingBlock)
        {
            return drawingBlock;
        }

        if (review.Mode == HonuaOgcStyleEncoding.MapLibre)
        {
            return await CheckLayerStyleSaveAsync(layerId!.Value, review, submitted);
        }

        var (storedStyle, block) = await ReadStoredLayerStyleAsync(layerId!.Value, new(review.StyleId, servedStyle));
        var rewrite = storedStyle is null ? new([review.StyleId]) : RewriteOfLayerStyle(review.StyleId, associations);
        return block ?? await CheckRendererSaveAsync(review, new(submitted, servedStyle, rewrite));
    }

    // Compares with the loaded style, because the edits were made on that one.
    private async Task<StyleSaveCheck> CheckLayerStyleSaveAsync(int layerId, Review review, string submitted)
    {
        var (storedStyle, block) = await ReadStoredLayerStyleAsync(layerId, new(review.StyleId, _loadedContent));
        if (block is not null)
        {
            return block;
        }

        return storedStyle is null
            ? CheckCatalogStyleSave(submitted)
            : new(ServedStyle.WithStoredAddresses(submitted, _loadedContent, storedStyle), null);
    }

    private StyleSaveCheck CheckCatalogStyleSave(string submitted) =>
        new(StyleData.ServerBaseUri is { } server ? ServedStyle.WithRelativeAddresses(submitted, _loadedContent, server) : submitted, null);

    private sealed record LoadedLayerStyle(string StyleId, string Content);

    // Gives neither a stored style nor a block for a "style-layer-{id}" style while the layer is drawn with another
    // one: the server then keeps it as a catalog style, and the layer's stored style is the other one.
    private async Task<(string? StoredStyle, StyleSaveBlock? Block)> ReadStoredLayerStyleAsync(int layerId, LoadedLayerStyle loaded)
    {
        var read = await Services.GetRequiredService<IHonuaAdminOperateClient>().GetLayerStyleAsync(layerId);
        if (read.Data is not { MapLibreStyle: { ValueKind: JsonValueKind.Object } style } layerStyle)
        {
            return (null, new($"Console could not read the stored style to check that it is complete here. Nothing was saved. {read.Issue?.Detail}", RetryStep));
        }

        var storedStyle = style.GetRawText();
        var isCopy = ServedStyle.IsCopyOf(loaded.Content, storedStyle);
        if (LayerStyleReference.IsMirroredStyle(loaded.StyleId) && (!isCopy || Math.Max(layerStyle.StyleVersion ?? 0, 1) != _impact!.StyleVersion))
        {
            return (null, null);
        }

        if (!isCopy)
        {
            return (null, new("The style that was loaded here is not the one the server stores for this layer, so Console cannot tell what this save would remove. Nothing was saved.",
                "Your edits are kept here. Reload to review the current style."));
        }

        var missing = ServedStyle.FindMissingParts(loaded.Content, storedStyle);
        return (storedStyle, missing.Count == 0
            ? null
            : new("The stored style has parts that were not loaded here, and saving would remove them. Nothing was saved. These parts would be lost:",
                "Your edits are kept here until you leave or reload. Reload to see whether these parts are loaded now.")
            {
                Losses = missing
            });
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

    private sealed record RendererSave(string Submitted, string StoredStyle, StyleRewrite Rewrite);

    private async Task<StyleSaveCheck> CheckRendererSaveAsync(Review review, RendererSave save)
    {
        var projected = await StyleData.GetStylesheetBoundAsync(review.StyleId, HonuaOgcStyleEncoding.Esri, review.Authority);
        if (FindReadBlock(projected, review) is { } readBlock)
        {
            return readBlock;
        }

        if (!ServedStyle.IsSame(_loadedContent, projected.Data!.Content))
        {
            return new StyleSaveBlock("The server gives another renderer for this style than the one that was loaded here. Nothing was saved.",
                "Your edits are kept here. Reload to review the current style.");
        }

        var losses = StyleRendererCoverage.FindLosses(save.StoredStyle, projected.Data.Content, save.Rewrite);
        if (losses.Count > 0)
        {
            return new StyleSaveBlock(
                "The GeoServices renderer mode replaces the whole stored style. These parts would be lost, or Console cannot confirm that they would be kept. Nothing was saved.",
                "To change this style without losing them, discard your edits, set Edit mode to MapLibre JSON and make the change there.")
            {
                Losses = losses
            };
        }

        return new(StyleRendererOpacity.WithStoredOpacity(save.Submitted, projected.Data.Content, save.StoredStyle), FindNextEditBlock(save.Submitted));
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
