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
    public void DrawingInfo_UniqueValuesAndLabels_RoundTripsCleanly()
    {
        var model = LayerStyleJsonCodec.CreateDefaultDrawing(LayerGeometryKind.Polygon, SampleFields);
        model.RendererType = LayerRendererType.UniqueValue;
        model.UniqueValueField = "zoning";
        model.DefaultLabel = "Unzoned";
        model.UniqueValues.Add(new LayerUniqueValueRow
        {
            Value = "R-1",
            Label = "Residential",
            Symbol = LayerStyleJsonCodec.CreateDefaultSymbol(LayerGeometryKind.Polygon, "#2563eb")
        });
        model.UniqueValues.Add(new LayerUniqueValueRow
        {
            Value = "C-2",
            Label = "Commercial",
            Symbol = LayerStyleJsonCodec.CreateDefaultSymbol(LayerGeometryKind.Polygon, "#dc2626")
        });
        model.Labels.Enabled = true;
        model.Labels.FieldName = "parcel_id";
        model.Labels.TextColor = "#111827";
        model.Labels.FontSize = 13;
        model.Labels.HaloEnabled = true;
        model.Labels.HaloColor = "#fef08a";

        var json = LayerStyleJsonCodec.SerializeDrawingInfo(model);
        using var doc = JsonDocument.Parse(json);
        Assert.Equal("uniqueValue", doc.RootElement.GetProperty("renderer").GetProperty("type").GetString());
        Assert.Equal("zoning", doc.RootElement.GetProperty("renderer").GetProperty("field1").GetString());
        Assert.Equal(2, doc.RootElement.GetProperty("renderer").GetProperty("uniqueValueInfos").GetArrayLength());
        var labelClass = doc.RootElement.GetProperty("labelingInfo")[0];
        Assert.Equal("$feature.parcel_id", labelClass.GetProperty("labelExpressionInfo").GetProperty("expression").GetString());

        var parsed = LayerStyleJsonCodec.ParseDrawingInfo(json, "Polygon", SampleFields);
        Assert.True(parsed.IsValidJson);
        Assert.Equal(LayerRendererType.UniqueValue, parsed.Model.RendererType);
        Assert.Equal("zoning", parsed.Model.UniqueValueField);
        Assert.Equal("Unzoned", parsed.Model.DefaultLabel);
        Assert.Equal(2, parsed.Model.UniqueValues.Count);
        Assert.Equal("R-1", parsed.Model.UniqueValues[0].Value);
        Assert.Equal("Residential", parsed.Model.UniqueValues[0].Label);
        Assert.Equal("#2563eb", parsed.Model.UniqueValues[0].Symbol.FillColor);
        Assert.True(parsed.Model.Labels.Enabled);
        Assert.Equal("parcel_id", parsed.Model.Labels.FieldName);
        Assert.Equal("#111827", parsed.Model.Labels.TextColor);
        Assert.Equal(13, parsed.Model.Labels.FontSize);
        Assert.True(parsed.Model.Labels.HaloEnabled);
        Assert.Equal("#fef08a", parsed.Model.Labels.HaloColor);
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
        var overrides = new FakeOverrideDataSource
        {
            View = new OperateLayerStyleOverrideView("res-parcels",
            [
                new OperateLayerStyleOverride("5", "maui", "Parcels")
            ]) { LayerId = 5, CanonicalResourceId = "res-parcels" },
            SaveResult = new OperateLayerStyleOverrideSaveResult(true)
        };
        var catalog = new FakeStyleCatalog
        {
            Catalog = new StudioMapStyleCatalog([new StudioMapStyleOption("streets", "Streets")], "streets", null)
        };

        ctx.Services.AddSingleton<IConsoleNotificationService, ConsoleNotificationService>();
        ctx.Services.AddSingleton<IOperateLayerStyleOverrideDataSource>(overrides);
        ctx.Services.AddSingleton<IStudioMapStyleCatalogDataSource>(catalog);

        var unsavedCounts = new List<int>();
        var cut = ctx.Render<LayerStyleBuilderPanel>(parameters => parameters
            .Add(p => p.ResourceId, "res-parcels")
            .Add(p => p.GeometryType, "Polygon")
            .Add(p => p.Fields, SampleFields)
            .Add(p => p.UnsavedCountChanged, count => unsavedCounts.Add(count)));

        // Base styles pills and Polygon SVG preview are visible.
        Assert.Contains("Streets", cut.Markup, StringComparison.Ordinal);
        Assert.Equal("polygon", cut.Find("[data-style-preview-svg]").GetAttribute("data-style-preview-svg"));

        // Edit visual simple symbol + enable labels.
        cut.Find("[data-style-fill-color]").Change("#dc2626");
        cut.Find("[data-style-transparency]").Change("15");
        cut.Find("[data-style-labels-enabled]").Change(true);
        cut.Find("[data-style-label-field]").Change("parcel_id");

        // Edit visual popup via field chip + visibility toggle.
        cut.Find("[data-style-popup-title]").Change("Parcel");
        cut.Find("[data-style-field-chip=\"parcel_id\"]").Click();
        cut.Find("[data-style-popup-field-visible=\"zoning\"]").Change(false);

        Assert.Equal("Parcel {parcel_id}", cut.Find("[data-style-popup-title]").GetAttribute("value"));
        Assert.Equal(2, unsavedCounts[^1]);

        // Collapsible Advanced JSON reflects visual edits bidirectionally.
        var drawingJson = cut.Find("[data-layer-style-drawing]").GetAttribute("value");
        var popupJson = cut.Find("[data-layer-style-popup]").GetAttribute("value");
        Assert.Contains("\"transparency\": 15", drawingJson, StringComparison.Ordinal);
        Assert.Contains("$feature.parcel_id", drawingJson, StringComparison.Ordinal);
        Assert.Contains("Parcel {parcel_id}", popupJson, StringComparison.Ordinal);

        // Save sends serialized GeoServices documents and clears unsaved count.
        cut.Find("[data-layer-style-save]").Click();
        Assert.NotNull(overrides.SavedEdit);
        Assert.Equal("5", overrides.SavedEdit!.LayerId);
        Assert.Contains("Parcel {parcel_id}", overrides.SavedEdit.PopupInfoJson, StringComparison.Ordinal);
        Assert.Contains("labelingInfo", overrides.SavedEdit.DrawingInfoJson, StringComparison.Ordinal);
        Assert.Single(cut.FindAll("[data-layer-style-saved]"));
        Assert.Equal(0, unsavedCounts[^1]);
    }

    [Fact]
    public void Panel_UniqueValuesAndClassBreaks_AddAndRemoveRowsAndSyncFromAdvancedJson()
    {
        using var ctx = new BunitContext();
        var overrides = new FakeOverrideDataSource
        {
            View = new OperateLayerStyleOverrideView("res-pts",
            [
                new OperateLayerStyleOverride("9", "maui", "Hydrants")
            ]) { LayerId = 9, CanonicalResourceId = "res-pts" },
            SaveResult = new OperateLayerStyleOverrideSaveResult(true)
        };

        ctx.Services.AddSingleton<IConsoleNotificationService, ConsoleNotificationService>();
        ctx.Services.AddSingleton<IOperateLayerStyleOverrideDataSource>(overrides);
        ctx.Services.AddSingleton<IStudioMapStyleCatalogDataSource>(new FakeStyleCatalog());

        var cut = ctx.Render<LayerStyleBuilderPanel>(parameters => parameters
            .Add(p => p.ResourceId, "res-pts")
            .Add(p => p.GeometryType, "Point")
            .Add(p => p.Fields, SampleFields));

        Assert.Equal("point", cut.Find("[data-style-preview-svg]").GetAttribute("data-style-preview-svg"));

        // Switch to Unique values -> seeds 1 row, add 2nd, remove 1st.
        cut.Find("[data-style-renderer-type=\"uniqueValue\"]").Click();
        Assert.Single(cut.FindAll("[data-style-unique-row]"));
        cut.Find("[data-style-add-unique]").Click();
        Assert.Equal(2, cut.FindAll("[data-style-unique-row]").Count);
        cut.Find("[data-style-remove-unique=\"0\"]").Click();
        Assert.Single(cut.FindAll("[data-style-unique-row]"));
        Assert.Contains("\"type\": \"uniqueValue\"", cut.Find("[data-layer-style-drawing]").GetAttribute("value"), StringComparison.Ordinal);

        // Switch to Class breaks -> seeds 1 row, add 2nd.
        cut.Find("[data-style-renderer-type=\"classBreaks\"]").Click();
        cut.Find("[data-style-add-break]").Click();
        Assert.Equal(2, cut.FindAll("[data-style-break-row]").Count);
        Assert.Contains("\"type\": \"classBreaks\"", cut.Find("[data-layer-style-drawing]").GetAttribute("value"), StringComparison.Ordinal);

        // Advanced JSON edits sync back into visual builder.
        cut.Find("[data-layer-style-drawing]").Change("{\"renderer\":{\"type\":\"simple\",\"symbol\":{\"type\":\"esriSMS\",\"color\":[16,185,129,255],\"size\":12}},\"transparency\":30}");
        Assert.Equal("true", cut.Find("[data-style-renderer-type=\"simple\"]").GetAttribute("aria-checked"));
        Assert.Equal("#10b981", cut.Find("[data-style-fill-color]").GetAttribute("value"));
        Assert.Equal("30", cut.Find("[data-style-transparency]").GetAttribute("value"));

        // Invalid raw JSON preserves exact raw text without crashing.
        cut.Find("[data-layer-style-popup]").Change("raw non-json draft");
        Assert.Equal("raw non-json draft", cut.Find("[data-layer-style-popup]").GetAttribute("value"));
        Assert.Single(cut.FindAll("[data-style-popup-json-error]"));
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

    private sealed class FakeStyleCatalog : IStudioMapStyleCatalogDataSource
    {
        public StudioMapStyleCatalog Catalog { get; set; } = StudioMapStyleCatalog.Empty;

        public Task<StudioMapStyleCatalog> GetStyleCatalogAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Catalog);

        public Task<HonuaAdminEndpointResult<HonuaOgcStylesheet>> GetStylesheetAsync(
            string styleId, HonuaOgcStyleEncoding encoding, CancellationToken cancellationToken = default) =>
            Task.FromResult(HonuaAdminEndpointResult<HonuaOgcStylesheet>.FromIssue(
                new HonuaAdminEndpointIssue("Missing binding", "GET /ogc/styles/{styleId}", "test")));

        public Task<HonuaOgcStyleSaveResult> SaveStylesheetAsync(
            string styleId, HonuaOgcStyleEncoding encoding, string content, bool strict, CancellationToken cancellationToken = default) =>
            Task.FromResult(HonuaOgcStyleSaveResult.Fail("Missing binding", "test"));
    }
}
