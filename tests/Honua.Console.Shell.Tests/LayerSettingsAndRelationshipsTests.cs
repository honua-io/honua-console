using System.Net;
using System.Text;
using System.Text.Json;
using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Components.Operate;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Tests;

public sealed class LayerSettingsAndRelationshipsTests
{
    private static readonly Uri BaseAddress = new("https://honua.test");

    private static readonly OperateServiceLayer ParcelsLayer =
        new(5, "Maui Parcels", "Polygon", "conn-1-layer-5", "parcels");

    private static readonly OperateServiceLayer OwnersLayer =
        new(6, "Parcel Owners", "None", "conn-1-layer-6", "owners");

    private static readonly ConsoleLayerField[] SampleFields =
    [
        new() { Name = "objectid", Type = "integer", Alias = "Object ID" },
        new() { Name = "parcel_name", Type = "string", Alias = "Parcel Name" },
        new() { Name = "globalid", Type = "uuid", Alias = "Global ID" },
        new() { Name = "updated_at", Type = "timestamp with time zone", Alias = "Updated At" },
    ];

    // ---- Metadata & Settings HTTP client tests ----

    [Fact]
    public async Task GetSettingsAsync_HydratesEditingPolicyDisplayAndTimeInfo()
    {
        var paths = new List<string>();
        var httpClient = CreateHttpClient(request =>
        {
            paths.Add(request.RequestUri!.AbsolutePath);
            return JsonResponse(HttpStatusCode.OK, """
            {
              "success": true,
              "data": {
                "serviceLayerIndex": 5,
                "layerId": 5,
                "layerName": "Maui Parcels",
                "editingPolicy": {
                  "allowCreate": true,
                  "allowUpdate": true,
                  "allowDelete": false,
                  "supportsAttachments": true,
                  "globalIdField": "globalid",
                  "canModify": true
                },
                "display": {
                  "minScale": 50000,
                  "maxScale": 500,
                  "defaultVisibility": true,
                  "displayField": "parcel_name"
                },
                "timeInfo": {
                  "startTimeField": "updated_at"
                }
              }
            }
            """);
        });

        var operation = new HonuaServerConsoleLayerMetadataOperation(CreateOperateClient(_ => JsonResponse(HttpStatusCode.OK, "{}")), httpClient);
        var snapshot = await operation.GetSettingsAsync("maui_service", 5);

        Assert.Single(paths);
        Assert.Equal("/api/v1/admin/services/maui_service/layers/5/metadata", paths[0]);
        Assert.True(snapshot.Hydrated);
        Assert.True(snapshot.EditingHydrated);
        Assert.True(snapshot.DisplayHydrated);
        Assert.Equal(50000d, snapshot.MinScale);
        Assert.Equal(500d, snapshot.MaxScale);
        Assert.Equal("parcel_name", snapshot.DisplayField);
        Assert.Equal("updated_at", snapshot.TimeField);
        Assert.Equal("globalid", snapshot.GlobalIdField);
        Assert.True(snapshot.AllowCreate);
        Assert.True(snapshot.AllowUpdate);
        Assert.False(snapshot.AllowDelete);
        Assert.True(snapshot.SupportsAttachments);
    }

    [Fact]
    public async Task GetSettingsAsync_FallsBackToStorageDisplayEndpointWhenMetadataIs404()
    {
        var paths = new List<string>();
        var httpClient = CreateHttpClient(request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            paths.Add(path);
            if (path.EndsWith("/metadata", StringComparison.Ordinal))
            {
                return JsonResponse(HttpStatusCode.NotFound, """{"title":"Not Found"}""");
            }

            return JsonResponse(HttpStatusCode.OK, """
            {
              "success": true,
              "data": {
                "minScale": 100000,
                "maxScale": 0,
                "displayField": "parcel_name",
                "timeInfo": { "startTimeField": "updated_at" }
              }
            }
            """);
        });

        var operation = new HonuaServerConsoleLayerMetadataOperation(CreateOperateClient(_ => JsonResponse(HttpStatusCode.OK, "{}")), httpClient);
        var snapshot = await operation.GetSettingsAsync("maui_service", 5);

        Assert.Equal(2, paths.Count);
        Assert.Equal("/api/v1/admin/metadata/layers/5/display", paths[1]);
        Assert.True(snapshot.Hydrated);
        Assert.False(snapshot.EditingHydrated);
        Assert.True(snapshot.DisplayHydrated);
        Assert.Equal(100000d, snapshot.MinScale);
        Assert.Equal("parcel_name", snapshot.DisplayField);
        Assert.Equal("updated_at", snapshot.TimeField);
    }

    [Fact]
    public async Task GetSettingsAsync_OlderServer404OnBothRoutes_ReturnsUnavailableGracefully()
    {
        var httpClient = CreateHttpClient(_ => JsonResponse(HttpStatusCode.NotFound, """{"title":"Not Found"}"""));
        var operation = new HonuaServerConsoleLayerMetadataOperation(CreateOperateClient(_ => JsonResponse(HttpStatusCode.OK, "{}")), httpClient);

        var snapshot = await operation.GetSettingsAsync("maui_service", 5);

        Assert.False(snapshot.Hydrated);
        Assert.False(snapshot.EditingHydrated);
        Assert.False(snapshot.DisplayHydrated);
    }

    [Fact]
    public async Task SetEditingAsync_WithDisplayAndTimeSettings_SendsCombinedPutBody()
    {
        HttpRequestMessage? captured = null;
        string? body = null;
        var httpClient = CreateHttpClient(request =>
        {
            captured = request;
            body = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            return JsonResponse(HttpStatusCode.OK, """{"success":true,"data":{"layerId":5}}""");
        });

        var operation = new HonuaServerConsoleLayerMetadataOperation(CreateOperateClient(_ => JsonResponse(HttpStatusCode.OK, "{}")), httpClient);
        var result = await operation.SetEditingAsync(new ConsoleLayerEditingChange
        {
            ServiceName = "maui_service",
            LayerId = 5,
            GlobalIdField = "globalid",
            AllowCreate = true,
            AllowUpdate = true,
            AllowDelete = false,
            SupportsAttachments = true,
            MinScale = 25000,
            ClearMaxScale = true,
            DisplayField = "parcel_name",
            TimeField = "updated_at",
        });

        Assert.True(result.Succeeded, result.Detail);
        Assert.Equal(HttpMethod.Put, captured!.Method);
        Assert.Equal("/api/v1/admin/services/maui_service/layers/5/metadata", captured.RequestUri!.AbsolutePath);

        using var doc = JsonDocument.Parse(body!);
        var root = doc.RootElement;
        Assert.Equal("globalid", root.GetProperty("editing").GetProperty("globalIdField").GetString());
        Assert.True(root.GetProperty("editing").GetProperty("create").GetBoolean());
        Assert.False(root.GetProperty("editing").GetProperty("delete").GetBoolean());
        Assert.Equal(25000d, root.GetProperty("display").GetProperty("minScale").GetDouble());
        Assert.True(root.GetProperty("display").GetProperty("clearMaxScale").GetBoolean());
        Assert.Equal("parcel_name", root.GetProperty("display").GetProperty("displayField").GetString());
        Assert.Equal("updated_at", root.GetProperty("timeInfo").GetProperty("startTimeField").GetString());
    }

    [Fact]
    public async Task SetEditingAsync_NonFeatureServerLayer_SendsPutToStorageDisplayRoute()
    {
        HttpRequestMessage? captured = null;
        string? body = null;
        var httpClient = CreateHttpClient(request =>
        {
            captured = request;
            body = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            return JsonResponse(HttpStatusCode.OK, """{"success":true,"data":{"layerId":5}}""");
        });

        var operation = new HonuaServerConsoleLayerMetadataOperation(CreateOperateClient(_ => JsonResponse(HttpStatusCode.OK, "{}")), httpClient);
        var result = await operation.SetEditingAsync(new ConsoleLayerEditingChange
        {
            ServiceName = string.Empty,
            LayerId = 5,
            MinScale = 12000,
            ClearTimeField = true,
        });

        Assert.True(result.Succeeded, result.Detail);
        Assert.Equal(HttpMethod.Put, captured!.Method);
        Assert.Equal("/api/v1/admin/metadata/layers/5/display", captured.RequestUri!.AbsolutePath);

        using var doc = JsonDocument.Parse(body!);
        Assert.Equal(12000d, doc.RootElement.GetProperty("minScale").GetDouble());
        Assert.Equal(string.Empty, doc.RootElement.GetProperty("timeInfo").GetProperty("startTimeField").GetString());
    }

    // ---- Foreign Keys HTTP client tests ----

    [Fact]
    public async Task GetForeignKeysAsync_ParsesDetectedPostGisForeignKeys()
    {
        string? path = null;
        var httpClient = CreateHttpClient(request =>
        {
            path = request.RequestUri!.AbsolutePath;
            return JsonResponse(HttpStatusCode.OK, """
            {
              "success": true,
              "data": {
                "storageLayerId": 5,
                "layerId": 5,
                "schemaName": "public",
                "tableName": "parcels",
                "foreignKeys": [
                  {
                    "constraintName": "fk_owners_parcel_id",
                    "direction": "incoming",
                    "originField": "objectid",
                    "destinationField": "parcel_id",
                    "relatedSchemaName": "public",
                    "relatedTableName": "owners",
                    "relatedStorageLayerId": 6,
                    "relatedLayerId": 6,
                    "relatedLayerName": "Parcel Owners",
                    "suggestedRole": "origin",
                    "suggestedCardinality": "one-to-many",
                    "suggestedName": "parcels_owners",
                    "alreadyConfigured": false
                  }
                ]
              }
            }
            """);
        });

        var operation = new HonuaServerConsoleLayerRelationshipsOperation(CreateOperateClient(_ => JsonResponse(HttpStatusCode.OK, "{}")), httpClient);
        var result = await operation.GetForeignKeysAsync(5);

        Assert.Equal("/api/v1/admin/metadata/layers/5/foreign-keys", path);
        Assert.True(result.Supported);
        Assert.Equal("public", result.SchemaName);
        Assert.Equal("parcels", result.TableName);
        var fk = Assert.Single(result.ForeignKeys);
        Assert.Equal("fk_owners_parcel_id", fk.ConstraintName);
        Assert.Equal("objectid", fk.OriginField);
        Assert.Equal("parcel_id", fk.DestinationField);
        Assert.Equal(6, fk.EffectiveRelatedLayerId);
        Assert.Equal("Parcel Owners", fk.RelatedLayerName);
        Assert.Equal("parcels_owners", fk.SuggestedName);
    }

    [Fact]
    public async Task GetForeignKeysAsync_On404_ReturnsUnsupportedGracefully()
    {
        var httpClient = CreateHttpClient(_ => JsonResponse(HttpStatusCode.NotFound, """{"title":"Not Found"}"""));
        var operation = new HonuaServerConsoleLayerRelationshipsOperation(CreateOperateClient(_ => JsonResponse(HttpStatusCode.OK, "{}")), httpClient);

        var result = await operation.GetForeignKeysAsync(5);

        Assert.False(result.Supported);
        Assert.Empty(result.ForeignKeys);
        Assert.False(string.IsNullOrWhiteSpace(result.Detail));
    }

    // ---- LayerSettingsPanel bUnit tests ----

    [Fact]
    public void LayerSettingsPanel_WhenHydrated_RendersCheckboxesAndDateFilteredTimeFields()
    {
        using var ctx = new BunitContext();
        ctx.Services.AddSingleton<IConsoleNotificationService, ConsoleNotificationService>();
        var metadata = new FakeMetadataOperation
        {
            Snapshot = new ConsoleLayerSettingsSnapshot
            {
                Hydrated = true,
                EditingHydrated = true,
                DisplayHydrated = true,
                LayerId = 5,
                ServiceName = "maui",
                MinScale = 50000,
                MaxScale = 500,
                DisplayField = "parcel_name",
                TimeField = "updated_at",
                GlobalIdField = "globalid",
                AllowCreate = true,
                AllowUpdate = true,
                AllowDelete = false,
                SupportsAttachments = true,
            },
        };
        ctx.Services.AddSingleton<IConsoleLayerMetadataOperation>(metadata);

        var exposures = new[] { Exposure("maui", "FeatureServer", ParcelsLayer) };
        var unsavedCounts = new List<int>();

        var cut = ctx.Render<LayerSettingsPanel>(p => p
            .Add(x => x.Exposures, exposures)
            .Add(x => x.Fields, SampleFields)
            .Add(x => x.UnsavedCountChanged, count => unsavedCounts.Add(count)));

        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("[data-editing-hydrated]")));

        // Exactly 1 FeatureServer service -> subtle metadata text, no service <select>.
        Assert.Empty(cut.FindAll("[data-editing-service]"));
        Assert.Contains("maui", cut.Find("[data-editing-service-readonly]").TextContent, StringComparison.Ordinal);

        // Real checkboxes rendered with hydrated states.
        Assert.Equal("checkbox", cut.Find("[data-editing-create]").GetAttribute("type"));
        Assert.True(cut.Find("[data-editing-create]").HasAttribute("checked"));
        Assert.False(cut.Find("[data-editing-delete]").HasAttribute("checked"));

        // Time field dropdown filters to date/timestamp columns only.
        var timeOptions = cut.FindAll("[data-settings-time-field] option").Select(o => o.GetAttribute("value")).ToArray();
        Assert.Equal(["", "updated_at"], timeOptions);

        // Toggle Allow delete and update Min scale -> unsaved count updates -> Reset restores baseline.
        cut.Find("[data-editing-delete]").Change(true);
        cut.Find("[data-settings-min-scale]").Change("75000");
        Assert.Equal(2, unsavedCounts.Last());

        cut.Find("[data-settings-reset]").Click();
        Assert.Equal(0, unsavedCounts.Last());
        Assert.False(cut.Find("[data-editing-delete]").HasAttribute("checked"));

        // Make an edit and save.
        cut.Find("[data-editing-delete]").Change(true);
        cut.Find("[data-settings-min-scale]").Change("25000");
        cut.Find("[data-editing-save]").Click();

        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("[data-editing-result]")));
        var saved = Assert.Single(metadata.SavedChanges);
        Assert.Equal("maui", saved.ServiceName);
        Assert.True(saved.AllowDelete);
        Assert.Equal(25000d, saved.MinScale);
        Assert.Equal(0, unsavedCounts.Last());
    }

    [Fact]
    public void LayerSettingsPanel_WhenUnhydrated_FallsBackToTriStateSelect()
    {
        using var ctx = new BunitContext();
        ctx.Services.AddSingleton<IConsoleNotificationService, ConsoleNotificationService>();
        ctx.Services.AddSingleton<IConsoleLayerMetadataOperation>(new FakeMetadataOperation
        {
            Snapshot = ConsoleLayerSettingsSnapshot.Unavailable(),
        });

        var exposures = new[]
        {
            Exposure("maui-a", "FeatureServer", ParcelsLayer),
            Exposure("maui-b", "FeatureServer", ParcelsLayer),
        };

        var cut = ctx.Render<LayerSettingsPanel>(p => p
            .Add(x => x.Exposures, exposures)
            .Add(x => x.Fields, SampleFields));

        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("[data-editing-fallback]")));

        // >1 FeatureServer service -> renders service dropdown.
        var serviceOptions = cut.FindAll("[data-editing-service] option").Select(o => o.GetAttribute("value")).ToArray();
        Assert.Equal(["maui-a", "maui-b"], serviceOptions);

        // Fallback renders <select> (TriStateSelect), not checkbox.
        Assert.Equal("SELECT", cut.Find("[data-editing-delete]").TagName, ignoreCase: true);
    }

    // ---- LayerRelationshipsPanel bUnit tests ----

    [Fact]
    public void LayerRelationshipsPanel_OneClickFkSuggestionPrefillsRowAndTracksUnsaved()
    {
        using var ctx = new BunitContext();
        ctx.Services.AddSingleton<IConsoleNotificationService, ConsoleNotificationService>();
        var relOp = new FakeRelationshipsOperation
        {
            Relationships = new ConsoleLayerRelationships { Bound = true, LayerId = 5, Relationships = [] },
            ForeignKeys = new ConsoleLayerForeignKeys
            {
                Supported = true,
                LayerId = 5,
                SchemaName = "public",
                TableName = "parcels",
                ForeignKeys =
                [
                    new ConsoleLayerForeignKeySuggestion
                    {
                        ConstraintName = "fk_owners_parcel",
                        Direction = "incoming",
                        OriginField = "objectid",
                        DestinationField = "parcel_id",
                        RelatedSchemaName = "public",
                        RelatedTableName = "owners",
                        RelatedStorageLayerId = 6,
                        RelatedLayerName = "Parcel Owners",
                        SuggestedRole = "origin",
                        SuggestedCardinality = "one-to-many",
                        SuggestedName = "parcels_owners",
                    },
                ],
            },
        };
        ctx.Services.AddSingleton<IConsoleLayerRelationshipsOperation>(relOp);

        var unsavedCounts = new List<int>();
        var cut = ctx.Render<LayerRelationshipsPanel>(p => p
            .Add(x => x.Layer, ParcelsLayer)
            .Add(x => x.CatalogLayers, [ParcelsLayer, OwnersLayer])
            .Add(x => x.Fields, SampleFields)
            .Add(x => x.UnsavedCountChanged, count => unsavedCounts.Add(count)));

        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("[data-fk-add]")));

        // Click 1-click "Add relationship" on the FK suggestion.
        cut.Find("[data-fk-add]").Click();

        // FK banner now shows "Added" and table has 1 pre-filled row.
        Assert.NotNull(cut.Find("[data-fk-added]"));
        Assert.Single(cut.FindAll("[data-relationship-row]"));
        Assert.Equal("parcels_owners", cut.Find("[data-rel-name]").GetAttribute("value"));
        Assert.Equal("parcel_id", cut.Find("[data-rel-destination]").GetAttribute("value"));
        Assert.Equal(1, unsavedCounts.Last());

        // Related layer picker shows "LayerName (#id)" options.
        var relatedTexts = cut.FindAll("[data-rel-related] option").Select(o => o.TextContent).ToArray();
        Assert.Contains("Parcel Owners (#6)", relatedTexts);

        // Save sends the pre-filled relationship payload.
        cut.Find("[data-rel-save]").Click();
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("[data-relationships-result]")));
        var saved = Assert.Single(relOp.LastSaved!);
        Assert.Equal("parcels_owners", saved.Name);
        Assert.Equal(6, saved.RelatedLayerId);
        Assert.Equal("objectid", saved.OriginField);
        Assert.Equal("parcel_id", saved.DestinationField);
        Assert.Equal(0, saved.EsriRelationshipId);
    }

    [Fact]
    public void LayerRelationshipsPanel_WhenForeignKeysUnsupported_ShowsFriendlyInfoNote()
    {
        using var ctx = new BunitContext();
        ctx.Services.AddSingleton<IConsoleNotificationService, ConsoleNotificationService>();
        ctx.Services.AddSingleton<IConsoleLayerRelationshipsOperation>(new FakeRelationshipsOperation
        {
            Relationships = new ConsoleLayerRelationships { Bound = true, LayerId = 5, Relationships = [] },
            ForeignKeys = ConsoleLayerForeignKeys.Unsupported("Foreign key detection is not supported on this server."),
        });

        var cut = ctx.Render<LayerRelationshipsPanel>(p => p
            .Add(x => x.Layer, ParcelsLayer)
            .Add(x => x.CatalogLayers, [ParcelsLayer, OwnersLayer])
            .Add(x => x.Fields, SampleFields));

        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("[data-fk-unsupported]")));
        Assert.Contains("not supported", cut.Find("[data-fk-unsupported]").TextContent, StringComparison.OrdinalIgnoreCase);

        // Adding two manual rows auto-increments GeoServices relationship id (0, 1).
        cut.Find("[data-rel-add]").Click();
        cut.Find("[data-rel-add]").Click();
        var esriInputs = cut.FindAll("[data-rel-esri]");
        Assert.Equal(2, esriInputs.Count);
        Assert.Equal("0", esriInputs[0].GetAttribute("value"));
        Assert.Equal("1", esriInputs[1].GetAttribute("value"));
    }

    // ---- Test helpers ----

    private static OperateLayerExposure Exposure(string serviceName, string protocols, OperateServiceLayer layer) =>
        new(
            new OperateServiceDetail(serviceName, serviceName, protocols, "Running", "honua-server", [layer], [], []),
            layer);

    private static HttpResponseMessage JsonResponse(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static HttpClient CreateHttpClient(Func<HttpRequestMessage, HttpResponseMessage> responder) =>
        new(new StubHandler(responder)) { BaseAddress = BaseAddress };

    private static IHonuaAdminOperateClient CreateOperateClient(Func<HttpRequestMessage, HttpResponseMessage> responder) =>
        new HonuaAdminOperateHttpClient(CreateHttpClient(responder), new HonuaAdminOperateClientOptions(BaseAddress, "test-key"));

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            _ = request.Content?.ReadAsStringAsync(cancellationToken).GetAwaiter().GetResult();
            return Task.FromResult(responder(request));
        }
    }

    private sealed class FakeMetadataOperation : IConsoleLayerMetadataOperation
    {
        public ConsoleLayerSettingsSnapshot Snapshot { get; init; } = ConsoleLayerSettingsSnapshot.Unavailable();
        public List<ConsoleLayerEditingChange> SavedChanges { get; } = [];

        public Task<ConsoleLayerSettingsSnapshot> GetSettingsAsync(
            string? serviceName,
            int layerId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(Snapshot);

        public Task<ConsoleSetLayerMetadataResult> SetEditingAsync(
            ConsoleLayerEditingChange change,
            CancellationToken cancellationToken = default)
        {
            SavedChanges.Add(change);
            return Task.FromResult(new ConsoleSetLayerMetadataResult
            {
                Succeeded = true,
                State = "Updated",
                Detail = "Saved.",
            });
        }
    }

    private sealed class FakeRelationshipsOperation : IConsoleLayerRelationshipsOperation
    {
        public ConsoleLayerRelationships Relationships { get; set; } = ConsoleLayerRelationships.Unbound("test");
        public ConsoleLayerForeignKeys ForeignKeys { get; set; } = ConsoleLayerForeignKeys.Unsupported();
        public IReadOnlyList<ConsoleLayerRelationship>? LastSaved { get; private set; }

        public Task<ConsoleLayerRelationships> GetRelationshipsAsync(int layerId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Relationships);

        public Task<ConsoleLayerForeignKeys> GetForeignKeysAsync(int layerId, CancellationToken cancellationToken = default) =>
            Task.FromResult(ForeignKeys);

        public Task<ConsoleSetRelationshipsResult> SetRelationshipsAsync(
            int layerId,
            IReadOnlyList<ConsoleLayerRelationship> relationships,
            CancellationToken cancellationToken = default)
        {
            LastSaved = relationships;
            Relationships = Relationships with { Relationships = relationships };
            return Task.FromResult(new ConsoleSetRelationshipsResult
            {
                Succeeded = true,
                State = "Updated",
                Detail = $"Saved {relationships.Count} relationship(s).",
            });
        }
    }
}
