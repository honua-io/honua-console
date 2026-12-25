using System.Text.Json;
using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Components.Operate;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Tests;

public sealed class LayerStyleBuilderTests
{
    private static readonly IReadOnlyList<ConsoleLayerField> SampleFields =
    [
        new ConsoleLayerField { Name = "objectid", Type = "esriFieldTypeOID", Alias = "Object ID" },
        new ConsoleLayerField { Name = "parcel_id", Type = "esriFieldTypeString", Alias = "Parcel ID" },
        new ConsoleLayerField { Name = "zoning", Type = "esriFieldTypeString", Alias = "Zoning Code" },
        new ConsoleLayerField { Name = "assessed_value", Type = "esriFieldTypeDouble", Alias = "Assessed Value" },
        new ConsoleLayerField { Name = "geom", Type = "esriFieldTypeGeometry", Alias = "Geometry" }
    ];

    [Theory]
    [InlineData("Point", LayerGeometryKind.Point, "esriSMS")]
    [InlineData("MultiLineString", LayerGeometryKind.Line, "esriSLS")]
    [InlineData("Polygon", LayerGeometryKind.Polygon, "esriSFS")]
    public void DrawingInfo_SimpleRenderer_RoundTripsAcrossGeometries(
        string geometryType,
        LayerGeometryKind expectedKind,
        string expectedSymbolType)
    {
        var model = LayerStyleJsonCodec.CreateDefaultDrawing(expectedKind, SampleFields);
        model.TransparencyPercent = 20;
        model.SimpleSymbol.FillColor = "#059669";
        model.SimpleSymbol.OutlineColor = "#064e3b";
        model.SimpleSymbol.OpacityPercent = 80;
        model.SimpleSymbol.Size = 14;
        model.SimpleSymbol.OutlineWidth = 2.5;

        var json = LayerStyleJsonCodec.SerializeDrawingInfo(model);
        using var doc = JsonDocument.Parse(json);
        var renderer = doc.RootElement.GetProperty("renderer");
        Assert.Equal("simple", renderer.GetProperty("type").GetString());
        Assert.Equal(expectedSymbolType, renderer.GetProperty("symbol").GetProperty("type").GetString());
        Assert.Equal(20, doc.RootElement.GetProperty("transparency").GetInt32());

        var parsed = LayerStyleJsonCodec.ParseDrawingInfo(json, geometryType, SampleFields);
        Assert.True(parsed.IsValidJson);
        Assert.Equal(LayerRendererType.Simple, parsed.Model.RendererType);
        Assert.Equal(expectedKind, parsed.Model.GeometryKind);
        Assert.Equal(20, parsed.Model.TransparencyPercent);
        Assert.Equal("#059669", parsed.Model.SimpleSymbol.FillColor);
        Assert.Equal(80, parsed.Model.SimpleSymbol.OpacityPercent);
        Assert.Equal(2.5, parsed.Model.SimpleSymbol.OutlineWidth);
        if (expectedKind == LayerGeometryKind.Point)
        {
            Assert.Equal(14, parsed.Model.SimpleSymbol.Size);
        }

        if (expectedKind != LayerGeometryKind.Line)
        {
            Assert.Equal("#064e3b", parsed.Model.SimpleSymbol.OutlineColor);
        }
    }

    [Fact]
    public void DrawingInfo_UniqueValuesAndLabels_SerializesGeoServicesRendererAndLabels()
    {
        var json = LayerStyleJsonCodec.SerializeDrawingInfo(ZonedParcelsWithLabels());

        using var doc = JsonDocument.Parse(json);
        var renderer = doc.RootElement.GetProperty("renderer");
        Assert.Equal("uniqueValue", renderer.GetProperty("type").GetString());
        Assert.Equal("zoning", renderer.GetProperty("field1").GetString());
        Assert.Equal(2, renderer.GetProperty("uniqueValueInfos").GetArrayLength());
        var labelClass = doc.RootElement.GetProperty("labelingInfo")[0];
        Assert.Equal("$feature.parcel_id", labelClass.GetProperty("labelExpressionInfo").GetProperty("expression").GetString());
    }

    [Fact]
    public void DrawingInfo_UniqueValuesAndLabels_RoundTripsCleanly()
    {
        var json = LayerStyleJsonCodec.SerializeDrawingInfo(ZonedParcelsWithLabels());

        var parsed = LayerStyleJsonCodec.ParseDrawingInfo(json, "Polygon", SampleFields);

        Assert.True(parsed.IsValidJson);
        Assert.Equal(LayerRendererType.UniqueValue, parsed.Model.RendererType);
        Assert.Equal("zoning", parsed.Model.UniqueValueField);
        Assert.Equal("Unzoned", parsed.Model.DefaultLabel);
        Assert.Equal(2, parsed.Model.UniqueValues.Count);
        Assert.Equal("R-1", parsed.Model.UniqueValues[0].Value);
        Assert.Equal("Residential", parsed.Model.UniqueValues[0].Label);
        Assert.Equal("#2563eb", parsed.Model.UniqueValues[0].Symbol.FillColor);
        var labels = parsed.Model.Labels;
        Assert.True(labels.Enabled);
        Assert.Equal("parcel_id", labels.FieldName);
        Assert.Equal("#111827", labels.TextColor);
        Assert.Equal(13, labels.FontSize);
        Assert.True(labels.HaloEnabled);
        Assert.Equal("#fef08a", labels.HaloColor);
    }

    [Fact]
    public void DrawingInfo_ClassBreaks_RoundTripsCleanly()
    {
        var model = LayerStyleJsonCodec.CreateDefaultDrawing(LayerGeometryKind.Polygon, SampleFields);
        model.RendererType = LayerRendererType.ClassBreaks;
        model.ClassBreaksField = "assessed_value";
        model.ClassBreaks.Add(new LayerClassBreakRow
        {
            MinValue = 0,
            MaxValue = 250000,
            Label = "Under $250k",
            Symbol = LayerStyleJsonCodec.CreateDefaultSymbol(LayerGeometryKind.Polygon, "#059669")
        });
        model.ClassBreaks.Add(new LayerClassBreakRow
        {
            MinValue = 250000,
            MaxValue = 1000000,
            Label = "$250k – $1M",
            Symbol = LayerStyleJsonCodec.CreateDefaultSymbol(LayerGeometryKind.Polygon, "#d97706")
        });

        var json = LayerStyleJsonCodec.SerializeDrawingInfo(model);
        var parsed = LayerStyleJsonCodec.ParseDrawingInfo(json, "Polygon", SampleFields);

        Assert.True(parsed.IsValidJson);
        Assert.Equal(LayerRendererType.ClassBreaks, parsed.Model.RendererType);
        Assert.Equal("assessed_value", parsed.Model.ClassBreaksField);
        Assert.Equal(2, parsed.Model.ClassBreaks.Count);
        Assert.Equal(0, parsed.Model.ClassBreaks[0].MinValue);
        Assert.Equal(250000, parsed.Model.ClassBreaks[0].MaxValue);
        Assert.Equal("Under $250k", parsed.Model.ClassBreaks[0].Label);
        Assert.Equal(1000000, parsed.Model.ClassBreaks[1].MaxValue);
    }

    [Fact]
    public void PopupInfo_RoundTripsAndMergesLayerFieldsWithoutGeometry()
    {
        const string initial = """
        {
          "title": "Parcel {parcel_id}",
          "description": "<p>Zoning: {zoning}</p>",
          "fieldInfos": [
            { "fieldName": "parcel_id", "label": "TMK", "visible": true },
            { "fieldName": "zoning", "label": "Zone", "visible": false }
          ]
        }
        """;

        var parsed = LayerStyleJsonCodec.ParsePopupInfo(initial, SampleFields);
        Assert.True(parsed.IsValidJson);
        Assert.Equal("Parcel {parcel_id}", parsed.Model.TitleTemplate);
        Assert.Equal("<p>Zoning: {zoning}</p>", parsed.Model.DescriptionTemplate);
        Assert.DoesNotContain(parsed.Model.FieldInfos, f => f.FieldName == "geom");

        var parcelField = Assert.Single(parsed.Model.FieldInfos, f => f.FieldName == "parcel_id");
        Assert.Equal("TMK", parcelField.Label);
        Assert.True(parcelField.Visible);

        var zoningField = Assert.Single(parsed.Model.FieldInfos, f => f.FieldName == "zoning");
        Assert.False(zoningField.Visible);

        // Fields omitted from an explicit fieldInfos list appear unchecked so admins can opt them in.
        var assessedField = Assert.Single(parsed.Model.FieldInfos, f => f.FieldName == "assessed_value");
        Assert.False(assessedField.Visible);

        var serialized = LayerStyleJsonCodec.SerializePopupInfo(parsed.Model);
        var reparsed = LayerStyleJsonCodec.ParsePopupInfo(serialized, SampleFields);
        Assert.True(reparsed.IsValidJson);
        Assert.Equal("Parcel {parcel_id}", reparsed.Model.TitleTemplate);
        Assert.Equal("<p>Zoning: {zoning}</p>", reparsed.Model.DescriptionTemplate);
        Assert.Equal("TMK", reparsed.Model.FieldInfos.Single(f => f.FieldName == "parcel_id").Label);
    }

    [Fact]
    public void InvalidJson_ReportsParseErrorGracefully()
    {
        var drawing = LayerStyleJsonCodec.ParseDrawingInfo("{not-valid", "Polygon", SampleFields);
        var popup = LayerStyleJsonCodec.ParsePopupInfo("plain text", SampleFields);

        Assert.False(drawing.IsValidJson);
        Assert.False(string.IsNullOrWhiteSpace(drawing.ErrorMessage));
        Assert.False(popup.IsValidJson);
        Assert.False(string.IsNullOrWhiteSpace(popup.ErrorMessage));
    }

    [Fact]
    public void ServiceEndpointResolver_FormatsGrpcTerrainAndElevationWithRealServerBaseUri()
    {
        var resolver = new OperateServiceEndpointResolver(new Uri("https://gis.example.test:8787/"));

        var endpoints = resolver.ForService("maui", ["Grpc", "Terrain", "Elevation", "FeatureServer"]);
        var grpc = Assert.Single(endpoints, e => e.Name == "Grpc");
        var terrain = Assert.Single(endpoints, e => e.Name == "Terrain");
        var elevation = Assert.Single(endpoints, e => e.Name == "Elevation");
        var featureServer = Assert.Single(endpoints, e => e.Name == "FeatureServer");

        Assert.Null(grpc.Url);
        Assert.Equal("https://gis.example.test:8787 · gRPC / gRPC-Web · geospatial.v1.FeatureService", grpc.Status);

        Assert.Null(terrain.Url);
        Assert.Contains("https://gis.example.test:8787/terrain/{datasetId}/tile.json", terrain.Status, StringComparison.Ordinal);

        Assert.Null(elevation.Url);
        Assert.Contains("https://gis.example.test:8787/elevation/{datasetId}/value", elevation.Status, StringComparison.Ordinal);

        Assert.Equal("https://gis.example.test:8787/rest/services/maui/FeatureServer", featureServer.Url);
    }

    [Fact]
    public void Panel_VisualRendererAndPopupEdits_SyncToJsonAndSave()
    {
        using var ctx = new BunitContext();
        var overrides = OverridesFor("res-parcels", 5, "Parcels");
        var unsavedCounts = new List<int>();
        var cut = RenderParcelsPanel(ctx, overrides, unsavedCounts);
        Assert.Contains("Streets", cut.Markup, StringComparison.Ordinal);
        Assert.Equal("polygon", cut.Find("[data-style-preview-svg]").GetAttribute("data-style-preview-svg"));

        EditFillLabelsAndPopup(cut);

        Assert.Equal("Parcel {parcel_id}", cut.Find("[data-style-popup-title]").GetAttribute("value"));
        Assert.Equal(2, unsavedCounts[^1]);
        var drawingJson = cut.Find("[data-layer-style-drawing]").GetAttribute("value");
        Assert.Contains("\"transparency\": 15", drawingJson, StringComparison.Ordinal);
        Assert.Contains("$feature.parcel_id", drawingJson, StringComparison.Ordinal);
        Assert.Contains("Parcel {parcel_id}", cut.Find("[data-layer-style-popup]").GetAttribute("value"), StringComparison.Ordinal);

        cut.Find("[data-layer-style-save]").Click();
        Assert.NotNull(overrides.SavedEdit);
        Assert.Equal("5", overrides.SavedEdit!.LayerId);
        Assert.Contains("Parcel {parcel_id}", overrides.SavedEdit.PopupInfoJson, StringComparison.Ordinal);
        Assert.Contains("labelingInfo", overrides.SavedEdit.DrawingInfoJson, StringComparison.Ordinal);
        Assert.Single(cut.FindAll("[data-layer-style-saved]"));
        Assert.Equal(0, unsavedCounts[^1]);
    }

    [Fact]
    public void Panel_SaveTheServerCannotDraw_ShowsTheServerRenderingWarning()
    {
        using var ctx = new BunitContext();
        var overrides = OverridesFor("res-parcels", 5, "Parcels");
        overrides.SaveResult = new OperateLayerStyleOverrideSaveResult(true) { Warning = "Saved, but honua-server draws a default style." };
        var cut = RenderParcelsPanel(ctx, overrides, []);

        cut.Find("[data-style-fill-color]").Change("#dc2626");
        cut.Find("[data-layer-style-save]").Click();

        Assert.Contains("default style", cut.Find("[data-layer-style-warning]").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Panel_UniqueValuesAndClassBreaks_AddAndRemoveRows()
    {
        using var ctx = new BunitContext();
        var cut = RenderHydrantsPanel(ctx);
        Assert.Equal("point", cut.Find("[data-style-preview-svg]").GetAttribute("data-style-preview-svg"));

        cut.Find("[data-style-renderer-type=\"uniqueValue\"]").Click();
        Assert.Single(cut.FindAll("[data-style-unique-row]"));
        cut.Find("[data-style-add-unique]").Click();
        Assert.Equal(2, cut.FindAll("[data-style-unique-row]").Count);
        cut.Find("[data-style-remove-unique=\"0\"]").Click();
        Assert.Single(cut.FindAll("[data-style-unique-row]"));
        Assert.Contains("\"type\": \"uniqueValue\"", cut.Find("[data-layer-style-drawing]").GetAttribute("value"), StringComparison.Ordinal);

        cut.Find("[data-style-renderer-type=\"classBreaks\"]").Click();
        cut.Find("[data-style-add-break]").Click();
        Assert.Equal(2, cut.FindAll("[data-style-break-row]").Count);
        Assert.Contains("\"type\": \"classBreaks\"", cut.Find("[data-layer-style-drawing]").GetAttribute("value"), StringComparison.Ordinal);
    }

    [Fact]
    public void Panel_AdvancedJsonEdits_SyncBackIntoTheVisualBuilderAndKeepInvalidDrafts()
    {
        using var ctx = new BunitContext();
        var cut = RenderHydrantsPanel(ctx);
        cut.Find("[data-style-renderer-type=\"classBreaks\"]").Click();
        Assert.Equal("false", cut.Find("[data-style-renderer-type=\"simple\"]").GetAttribute("aria-checked"));

        cut.Find("[data-layer-style-drawing]").Change("{\"renderer\":{\"type\":\"simple\",\"symbol\":{\"type\":\"esriSMS\",\"color\":[16,185,129,255],\"size\":12}},\"transparency\":30}");
        Assert.Equal("true", cut.Find("[data-style-renderer-type=\"simple\"]").GetAttribute("aria-checked"));
        Assert.Equal("#10b981", cut.Find("[data-style-fill-color]").GetAttribute("value"));
        Assert.Equal("30", cut.Find("[data-style-transparency]").GetAttribute("value"));

        cut.Find("[data-layer-style-popup]").Change("raw non-json draft");
        Assert.Equal("raw non-json draft", cut.Find("[data-layer-style-popup]").GetAttribute("value"));
        Assert.Single(cut.FindAll("[data-style-popup-json-error]"));
    }

    [Fact]
    public void Panel_VisualEdit_KeepsDrawingSettingsTheVisualEditorDoesNotModel()
    {
        using var ctx = new BunitContext();
        var cut = RenderHydrantsPanel(ctx);
        cut.Find("[data-layer-style-drawing]").Change(
            "{\"renderer\":{\"type\":\"simple\",\"rotationExpression\":\"[heading]\",\"symbol\":{\"type\":\"esriSMS\",\"color\":[16,185,129,255],\"size\":12}},"
            + "\"labelingInfo\":[{\"labelExpressionInfo\":{\"expression\":\"$feature.name\"}},{\"labelExpressionInfo\":{\"expression\":\"$feature.owner\"}}]}");

        cut.Find("[data-style-transparency]").Change("40");

        var drawing = cut.Find("[data-layer-style-drawing]").GetAttribute("value");
        Assert.Contains("\"transparency\": 40", drawing, StringComparison.Ordinal);
        Assert.Contains("rotationExpression", drawing, StringComparison.Ordinal);
        Assert.Contains("$feature.owner", drawing, StringComparison.Ordinal);
    }

    private const string ServedPointDrawing = """
        {"renderer":{"type":"simple","symbol":{"type":"esriSMS","style":"esriSMSCircle","color":[45,105,165,255],"size":6,
        "outline":{"type":"esriSLS","style":"esriSLSSolid","color":[45,105,165,255],"width":1}},"label":"","description":""},
        "transparency":0,"labelingInfo":null}
        """;

    [Fact]
    public void Panel_WithoutAnOverride_StartsFromTheServedDrawing()
    {
        using var ctx = new BunitContext();
        var unsavedCounts = new List<int>();
        var cut = RenderServedHydrantsPanel(ctx, ServedHydrants(), unsavedCounts);

        Assert.Equal("#2d69a5", cut.Find("[data-style-fill-color]").GetAttribute("value"));
        Assert.Equal("6", cut.Find("[data-style-size]").GetAttribute("value"));
        Assert.Equal("#2d69a5", cut.Find("[data-style-outline-color]").GetAttribute("value"));
        Assert.Equal("1", cut.Find("[data-style-outline-width]").GetAttribute("value"));
        Assert.Contains("\"size\":6", cut.Find("[data-layer-style-drawing]").GetAttribute("value"), StringComparison.Ordinal);
        Assert.Equal(0, unsavedCounts[^1]);
    }

    [Fact]
    public void Panel_SavingAFillChangeOnTheServedDrawing_KeepsItsSizeAndOutline()
    {
        using var ctx = new BunitContext();
        var overrides = ServedHydrants();
        var cut = RenderServedHydrantsPanel(ctx, overrides, []);

        cut.Find("[data-style-fill-color]").Change("#dc2626");
        cut.Find("[data-layer-style-save]").Click();

        using var saved = JsonDocument.Parse(overrides.SavedEdit!.DrawingInfoJson!);
        var symbol = saved.RootElement.GetProperty("renderer").GetProperty("symbol");
        Assert.Equal(new[] { 220, 38, 38, 255 }, symbol.GetProperty("color").EnumerateArray().Select(c => c.GetInt32()));
        Assert.Equal(6, symbol.GetProperty("size").GetDouble());
        Assert.Equal(new[] { 45, 105, 165, 255 }, symbol.GetProperty("outline").GetProperty("color").EnumerateArray().Select(c => c.GetInt32()));
        Assert.Equal(1, symbol.GetProperty("outline").GetProperty("width").GetDouble());
    }

    [Fact]
    public void Panel_SavingOnlyThePopup_LeavesTheServedDrawingUnstored()
    {
        using var ctx = new BunitContext();
        var overrides = ServedHydrants();
        var cut = RenderServedHydrantsPanel(ctx, overrides, []);

        cut.Find("[data-style-popup-title]").Change("Hydrant");
        cut.Find("[data-layer-style-save]").Click();

        Assert.Contains("Hydrant", overrides.SavedEdit!.PopupInfoJson, StringComparison.Ordinal);
        Assert.Null(overrides.SavedEdit.DrawingInfoJson);
    }

    [Fact]
    public void Panel_ClearingTheServedDrawingAndSaving_ShowsTheServedDrawingAgain()
    {
        using var ctx = new BunitContext();
        var overrides = ServedHydrants();
        var unsavedCounts = new List<int>();
        var cut = RenderServedHydrantsPanel(ctx, overrides, unsavedCounts);

        cut.Find("[data-layer-style-drawing]").Change(string.Empty);
        Assert.Equal(1, unsavedCounts[^1]);
        cut.Find("[data-layer-style-save]").Click();

        Assert.Equal(string.Empty, overrides.SavedEdit!.DrawingInfoJson);
        Assert.Equal(0, unsavedCounts[^1]);
        Assert.Equal("6", cut.Find("[data-style-size]").GetAttribute("value"));
    }

    private static FakeOverrideDataSource ServedHydrants()
    {
        var overrides = OverridesFor("res-pts", 9, "Hydrants");
        var layer = overrides.View.Layers[0] with { ServedDrawingInfoJson = ServedPointDrawing };
        overrides.View = overrides.View with { Layers = [layer] };
        return overrides;
    }

    private static IRenderedComponent<LayerStyleBuilderPanel> RenderServedHydrantsPanel(BunitContext ctx, FakeOverrideDataSource overrides, List<int> unsavedCounts)
    {
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton<IConsoleNotificationService, ConsoleNotificationService>();
        ctx.Services.AddSingleton<IOperateLayerStyleOverrideDataSource>(overrides);
        ctx.Services.AddSingleton<IStudioMapStyleCatalogDataSource>(new TestMapStyles());
        return ctx.Render<LayerStyleBuilderPanel>(parameters => parameters
            .Add(p => p.ResourceId, "res-pts")
            .Add(p => p.GeometryType, "Point")
            .Add(p => p.Fields, SampleFields)
            .Add(p => p.UnsavedCountChanged, count => unsavedCounts.Add(count)));
    }

    private static LayerDrawingStyleModel ZonedParcelsWithLabels()
    {
        var model = LayerStyleJsonCodec.CreateDefaultDrawing(LayerGeometryKind.Polygon, SampleFields);
        model.RendererType = LayerRendererType.UniqueValue;
        model.UniqueValueField = "zoning";
        model.DefaultLabel = "Unzoned";
        model.UniqueValues.Add(new LayerUniqueValueRow { Value = "R-1", Label = "Residential", Symbol = LayerStyleJsonCodec.CreateDefaultSymbol(LayerGeometryKind.Polygon, "#2563eb") });
        model.UniqueValues.Add(new LayerUniqueValueRow { Value = "C-2", Label = "Commercial", Symbol = LayerStyleJsonCodec.CreateDefaultSymbol(LayerGeometryKind.Polygon, "#dc2626") });
        model.Labels.Enabled = true;
        model.Labels.FieldName = "parcel_id";
        model.Labels.TextColor = "#111827";
        model.Labels.FontSize = 13;
        model.Labels.HaloEnabled = true;
        model.Labels.HaloColor = "#fef08a";
        return model;
    }

    private static FakeOverrideDataSource OverridesFor(string resourceId, int layerId, string layerName) => new()
    {
        View = new OperateLayerStyleOverrideView(resourceId,
        [
            new OperateLayerStyleOverride(layerId.ToString(System.Globalization.CultureInfo.InvariantCulture), "maui", layerName)
        ])
        { LayerId = layerId, CanonicalResourceId = resourceId },
        SaveResult = new OperateLayerStyleOverrideSaveResult(true)
    };

    private static IRenderedComponent<LayerStyleBuilderPanel> RenderParcelsPanel(BunitContext ctx, FakeOverrideDataSource overrides, List<int> unsavedCounts)
    {
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton<IConsoleNotificationService, ConsoleNotificationService>();
        ctx.Services.AddSingleton<IOperateLayerStyleOverrideDataSource>(overrides);
        ctx.Services.AddSingleton<IStudioMapStyleCatalogDataSource>(new TestMapStyles
        {
            Catalog = new StudioMapStyleCatalog([new StudioMapStyleOption("streets", "Streets")], "streets", null)
        });
        return ctx.Render<LayerStyleBuilderPanel>(parameters => parameters
            .Add(p => p.ResourceId, "res-parcels")
            .Add(p => p.GeometryType, "Polygon")
            .Add(p => p.Fields, SampleFields)
            .Add(p => p.UnsavedCountChanged, count => unsavedCounts.Add(count)));
    }

    private static IRenderedComponent<LayerStyleBuilderPanel> RenderHydrantsPanel(BunitContext ctx)
    {
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton<IConsoleNotificationService, ConsoleNotificationService>();
        ctx.Services.AddSingleton<IOperateLayerStyleOverrideDataSource>(OverridesFor("res-pts", 9, "Hydrants"));
        ctx.Services.AddSingleton<IStudioMapStyleCatalogDataSource>(new TestMapStyles());
        return ctx.Render<LayerStyleBuilderPanel>(parameters => parameters
            .Add(p => p.ResourceId, "res-pts")
            .Add(p => p.GeometryType, "Point")
            .Add(p => p.Fields, SampleFields));
    }

    private static void EditFillLabelsAndPopup(IRenderedComponent<LayerStyleBuilderPanel> cut)
    {
        cut.Find("[data-style-fill-color]").Change("#dc2626");
        cut.Find("[data-style-transparency]").Change("15");
        cut.Find("[data-style-labels-enabled]").Change(true);
        cut.Find("[data-style-label-field]").Change("parcel_id");
        cut.Find("[data-style-popup-title]").Change("Parcel");
        cut.Find("[data-style-field-chip=\"parcel_id\"]").Click();
        cut.Find("[data-style-popup-field-visible=\"zoning\"]").Change(false);
    }

    private sealed class FakeOverrideDataSource : IOperateLayerStyleOverrideDataSource
    {
        public OperateLayerStyleOverrideView View { get; set; } = new("res-1", []);
        public OperateLayerStyleOverrideSaveResult? SaveResult { get; set; }
        public OperateLayerStyleOverrideEdit? SavedEdit { get; private set; }

        public Task<OperateLayerStyleOverrideView> GetOverridesAsync(string resourceId, CancellationToken cancellationToken = default) =>
            Task.FromResult(View);

        public Task<OperateLayerStyleOverrideSaveResult> SaveOverrideAsync(OperateLayerStyleOverrideEdit edit, CancellationToken cancellationToken = default)
        {
            SavedEdit = edit;
            return Task.FromResult(SaveResult ?? new OperateLayerStyleOverrideSaveResult(true));
        }
    }
}
