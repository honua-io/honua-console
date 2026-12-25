using System.Net;
using System.Text;
using System.Text.Json;
using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Components.Operate;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Honua.Console.TestSupport;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Tests;

public sealed class LayerRelationshipsPanelTests
{
    private static readonly Uri BaseAddress = new("https://honua.test");
    private static readonly Uri PrefixedBaseAddress = new("https://honua.test/honua/");

    private static readonly OperateServiceLayer ParcelsLayer =
        new(5, "Maui Parcels", "Polygon", "conn-1-layer-5", "parcels");

    private static readonly OperateServiceLayer OwnersLayer =
        new(6, "Parcel Owners", "None", "conn-1-layer-6", "owners");

    private static readonly ConsoleLayerField[] SampleFields =
    [
        new() { Name = "objectid", Type = "integer", Alias = "Object ID" },
        new() { Name = "parcel_name", Type = "string", Alias = "Parcel Name" },
    ];

    private const string ForeignKeysJson = """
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
        """;

    [Fact]
    public async Task GetForeignKeysAsync_ParsesDetectedPostGisForeignKeysAndPreservesPrefix()
    {
        string? path = null;
        var httpClient = CreateHttpClient(PrefixedBaseAddress, request =>
        {
            path = request.RequestUri!.AbsolutePath;
            return JsonResponse(HttpStatusCode.OK, ForeignKeysJson);
        });

        var operation = new HonuaServerConsoleLayerRelationshipsOperation(CreateOperateClient(), httpClient);
        var result = await operation.GetForeignKeysAsync(5);

        Assert.Equal("/honua/api/v1/admin/metadata/layers/5/foreign-keys", path);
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
        var httpClient = CreateHttpClient(BaseAddress, _ => JsonResponse(HttpStatusCode.NotFound, """{"title":"Not Found"}"""));
        var operation = new HonuaServerConsoleLayerRelationshipsOperation(CreateOperateClient(), httpClient);

        var result = await operation.GetForeignKeysAsync(5);

        Assert.False(result.Supported);
        Assert.Empty(result.ForeignKeys);
        Assert.False(string.IsNullOrWhiteSpace(result.Detail));
    }

    [Fact]
    public void LayerRelationshipsPanel_OneClickFkSuggestionPrefillsRowAndTracksUnsaved()
    {
        using var ctx = new BunitContext();
        _ = new NumberCheckInterop(ctx);
        ctx.Services.AddSingleton<IConsoleNotificationService, ConsoleNotificationService>();
        var relOp = CreateFakeWithForeignKey();
        ctx.Services.AddSingleton<IConsoleLayerRelationshipsOperation>(relOp);

        var unsavedCounts = new List<int>();
        var cut = RenderPanel(ctx, unsavedCounts);
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("[data-fk-add]")));

        cut.Find("[data-fk-add]").Click();
        Assert.NotNull(cut.Find("[data-fk-added]"));
        Assert.Single(cut.FindAll("[data-relationship-row]"));
        Assert.Equal("parcels_owners", cut.Find("[data-rel-name]").GetAttribute("value"));
        Assert.Equal("parcel_id", cut.Find("[data-rel-destination]").GetAttribute("value"));
        Assert.Equal(1, unsavedCounts.Last());
        Assert.Contains("Parcel Owners (#6)", cut.FindAll("[data-rel-related] option").Select(o => o.TextContent));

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
        _ = new NumberCheckInterop(ctx);
        ctx.Services.AddSingleton<IConsoleNotificationService, ConsoleNotificationService>();
        ctx.Services.AddSingleton<IConsoleLayerRelationshipsOperation>(new FakeRelationshipsOperation
        {
            Relationships = new ConsoleLayerRelationships { Bound = true, LayerId = 5, Relationships = [] },
            ForeignKeys = ConsoleLayerForeignKeys.Unsupported("Foreign key detection is not supported on this server."),
        });

        var cut = RenderPanel(ctx, []);
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("[data-fk-unsupported]")));
        Assert.Contains("not supported", cut.Find("[data-fk-unsupported]").TextContent, StringComparison.OrdinalIgnoreCase);

        cut.Find("[data-rel-add]").Click();
        cut.Find("[data-rel-add]").Click();
        var esriInputs = cut.FindAll("[data-rel-esri]");
        Assert.Equal(2, esriInputs.Count);
        Assert.Equal("0", esriInputs[0].GetAttribute("value"));
        Assert.Equal("1", esriInputs[1].GetAttribute("value"));
    }

    [Fact]
    public void LayerRelationshipsPanel_SavingNewRows_SendsAUniqueIdForEachAndKeepsExistingIds()
    {
        const string storedJson = """
            {"success":true,"data":{"storageLayerId":5,"relationships":[
              {"id":"rel-5-0","name":"parcel_zones","relatedStorageLayerId":6,"role":"origin","cardinality":"one-to-many",
               "originField":"objectid","destinationField":"zone_id","esriRelationshipId":0,"composite":false}]}}
            """;
        var savedBodies = new List<string>();
        using var ctx = new BunitContext();
        _ = new NumberCheckInterop(ctx);
        ctx.Services.AddSingleton<IConsoleNotificationService, ConsoleNotificationService>();
        ctx.Services.AddSingleton<IConsoleLayerRelationshipsOperation>(new HonuaServerConsoleLayerRelationshipsOperation(
            CreateOperateClient(request =>
            {
                if (request.Method != HttpMethod.Put) return JsonResponse(HttpStatusCode.OK, storedJson);
                savedBodies.Add(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
                return JsonResponse(HttpStatusCode.BadRequest, """{"title":"Bad Request"}""");
            }),
            CreateHttpClient(BaseAddress, _ => JsonResponse(HttpStatusCode.OK, ForeignKeysJson))));
        var cut = RenderPanel(ctx, []);
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("[data-fk-add]")));

        cut.Find("[data-fk-add]").Click();
        cut.Find("[data-rel-add]").Click();
        cut.Find("[data-rel-save]").Click();
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("[data-relationships-result]")));
        cut.Find("[data-rel-save]").Click();
        cut.WaitForAssertion(() => Assert.Equal(2, savedBodies.Count));

        var firstIds = ReadRelationshipIds(savedBodies[0]);
        Assert.Equal(3, firstIds.Length);
        Assert.Equal("rel-5-0", firstIds[0]);
        Assert.DoesNotContain(firstIds, string.IsNullOrWhiteSpace);
        Assert.Equal(3, firstIds.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(firstIds, ReadRelationshipIds(savedBodies[1]));
    }

    [Fact]
    public void LayerRelationshipsPanel_SavingImportedDestinationRole_PreservesDestination()
    {
        const string storedJson = """
            {"success":true,"data":{"storageLayerId":5,"relationships":[
              {"id":"rel-imported-0","name":"owner_parcels","relatedStorageLayerId":6,"role":"esriRelRoleDestination",
               "cardinality":"one-to-many","originField":"parcel_id","destinationField":"objectid","esriRelationshipId":0,"composite":false}]}}
            """;
        string? savedBody = null;
        using var ctx = new BunitContext();
        _ = new NumberCheckInterop(ctx);
        ctx.Services.AddSingleton<IConsoleNotificationService, ConsoleNotificationService>();
        ctx.Services.AddSingleton<IConsoleLayerRelationshipsOperation>(new HonuaServerConsoleLayerRelationshipsOperation(
            CreateOperateClient(request =>
            {
                if (request.Method != HttpMethod.Put) return JsonResponse(HttpStatusCode.OK, storedJson);
                savedBody = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                return JsonResponse(HttpStatusCode.OK, storedJson);
            }),
            CreateHttpClient(BaseAddress, _ => JsonResponse(HttpStatusCode.NotFound, """{"title":"Not Found"}"""))));
        var cut = RenderPanel(ctx, []);
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("[data-rel-role]")));

        Assert.Equal("destination", cut.Find("[data-rel-role]").GetAttribute("value"));
        cut.Find("[data-rel-name]").Change("owned_parcels");
        cut.Find("[data-rel-save]").Click();
        cut.WaitForAssertion(() => Assert.NotNull(savedBody));

        using var document = JsonDocument.Parse(savedBody!);
        var savedRole = document.RootElement.GetProperty("relationships")[0].GetProperty("role").GetString();
        Assert.Equal("destination", savedRole);
    }

    [Fact]
    public void LayerRelationshipsPanel_ProposesLowestFreeIdAcrossServiceLayers()
    {
        var service = new OperateServiceDetail(
            "cadastre", "Cadastre", "FeatureServer", "Running", "honua-server",
            [ParcelsLayer, OwnersLayer], [], []);
        using var ctx = new BunitContext();
        _ = new NumberCheckInterop(ctx);
        ctx.Services.AddSingleton<IConsoleNotificationService, ConsoleNotificationService>();
        ctx.Services.AddSingleton<IConsoleLayerRelationshipsOperation>(new FakeRelationshipsOperation
        {
            ByLayer =
            {
                [5] = new ConsoleLayerRelationships
                {
                    Bound = true,
                    LayerId = 5,
                    Relationships =
                    [
                        new ConsoleLayerRelationship { Id = "rel-0", Name = "a", RelatedLayerId = 6, EsriRelationshipId = 0 },
                        new ConsoleLayerRelationship { Id = "rel-2", Name = "b", RelatedLayerId = 6, EsriRelationshipId = 2 },
                    ],
                },
                [6] = new ConsoleLayerRelationships { Bound = true, LayerId = 6, Relationships = [] },
            },
        });

        var cut = ctx.Render<LayerRelationshipsPanel>(p => p
            .Add(x => x.Layer, OwnersLayer)
            .Add(x => x.CatalogLayers, [ParcelsLayer, OwnersLayer])
            .Add(x => x.Services, [service])
            .Add(x => x.Fields, SampleFields));
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("[data-rel-add]")));

        cut.Find("[data-rel-add]").Click();
        cut.Find("[data-rel-add]").Click();
        var ids = cut.FindAll("[data-rel-esri]").Select(input => input.GetAttribute("value")).ToArray();
        Assert.Equal<string?>(["1", "3"], ids);
    }

    [Fact]
    public void LayerRelationshipsPanel_WhenServiceLayersIncomplete_LoadsFullServiceToAvoidClash()
    {
        var partialService = new OperateServiceDetail(
            "cadastre", "Cadastre", "FeatureServer", "Running", "honua-server",
            [OwnersLayer], [], [])
        { ReportedLayerCount = 2 };
        var fullService = partialService with { Layers = [ParcelsLayer, OwnersLayer], ReportedLayerCount = null };
        using var ctx = new BunitContext();
        _ = new NumberCheckInterop(ctx);
        ctx.Services.AddSingleton<IConsoleNotificationService, ConsoleNotificationService>();
        ctx.Services.AddSingleton<IOperateTransitionDataSource>(new SingleServiceDataSource(fullService));
        ctx.Services.AddSingleton<IConsoleLayerRelationshipsOperation>(new FakeRelationshipsOperation
        {
            ByLayer =
            {
                [5] = new ConsoleLayerRelationships
                {
                    Bound = true,
                    LayerId = 5,
                    Relationships = [new ConsoleLayerRelationship { Id = "rel-0", Name = "a", RelatedLayerId = 6, EsriRelationshipId = 0 }],
                },
                [6] = new ConsoleLayerRelationships { Bound = true, LayerId = 6, Relationships = [] },
            },
        });

        var cut = ctx.Render<LayerRelationshipsPanel>(p => p
            .Add(x => x.Layer, OwnersLayer)
            .Add(x => x.CatalogLayers, [OwnersLayer])
            .Add(x => x.Services, [partialService])
            .Add(x => x.Fields, SampleFields));
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("[data-rel-add]")));

        cut.Find("[data-rel-add]").Click();
        Assert.Equal("1", cut.Find("[data-rel-esri]").GetAttribute("value"));
    }

    [Fact]
    public void LayerRelationshipsPanel_WhenSiblingRelationshipsUnreadable_DoesNotProposeId()
    {
        var service = new OperateServiceDetail(
            "cadastre", "Cadastre", "FeatureServer", "Running", "honua-server",
            [ParcelsLayer, OwnersLayer], [], []);
        using var ctx = new BunitContext();
        _ = new NumberCheckInterop(ctx);
        ctx.Services.AddSingleton<IConsoleNotificationService, ConsoleNotificationService>();
        ctx.Services.AddSingleton<IConsoleLayerRelationshipsOperation>(new FakeRelationshipsOperation
        {
            ByLayer =
            {
                [5] = ConsoleLayerRelationships.Unbound("Timeout"),
                [6] = new ConsoleLayerRelationships { Bound = true, LayerId = 6, Relationships = [] },
            },
        });

        var cut = ctx.Render<LayerRelationshipsPanel>(p => p
            .Add(x => x.Layer, OwnersLayer)
            .Add(x => x.CatalogLayers, [ParcelsLayer, OwnersLayer])
            .Add(x => x.Services, [service])
            .Add(x => x.Fields, SampleFields));
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("[data-rel-add]")));

        cut.Find("[data-rel-add]").Click();
        Assert.True(string.IsNullOrEmpty(cut.Find("[data-rel-esri]").GetAttribute("value")));
    }

    [Fact]
    public async Task LayerRelationshipServiceIds_ReadsSiblingLayersConcurrently()
    {
        var thirdLayer = new OperateServiceLayer(7, "Zones", "Polygon", "conn-1-layer-7", "zones");
        var service = new OperateServiceDetail(
            "cadastre", "Cadastre", "FeatureServer", "Running", "honua-server",
            [ParcelsLayer, OwnersLayer, thirdLayer], [], []);
        var bothStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var startedCount = 0;
        var lookup = new LayerRelationshipServiceIds(
            new FakeRelationshipsOperation
            {
                OnGet = async layerId =>
                {
                    if (Interlocked.Increment(ref startedCount) == 2) bothStarted.TrySetResult();
                    await bothStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
                    return new ConsoleLayerRelationships
                    {
                        Bound = true,
                        LayerId = layerId,
                        Relationships = [new ConsoleLayerRelationship { Id = $"rel-{layerId}", EsriRelationshipId = layerId - 5 }],
                    };
                },
            },
            operateData: null);

        var ids = await lookup.LoadOtherLayerIdsAsync([service], OwnersLayer.LayerId);

        Assert.NotNull(ids);
        Assert.Equal([0, 2], ids!.Order());
    }

    private static string?[] ReadRelationshipIds(string body)
    {
        using var document = JsonDocument.Parse(body);
        return document.RootElement.GetProperty("relationships").EnumerateArray()
            .Select(relationship => relationship.GetProperty("id").GetString())
            .ToArray();
    }

    private static IRenderedComponent<LayerRelationshipsPanel> RenderPanel(BunitContext ctx, List<int> unsavedCounts) =>
        ctx.Render<LayerRelationshipsPanel>(p => p
            .Add(x => x.Layer, ParcelsLayer)
            .Add(x => x.CatalogLayers, [ParcelsLayer, OwnersLayer])
            .Add(x => x.Fields, SampleFields)
            .Add(x => x.UnsavedCountChanged, count => unsavedCounts.Add(count)));

    private static FakeRelationshipsOperation CreateFakeWithForeignKey() => new()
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

    private static HttpResponseMessage JsonResponse(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static HttpClient CreateHttpClient(Uri baseAddress, Func<HttpRequestMessage, HttpResponseMessage> responder) =>
        new(new StubHandler(responder)) { BaseAddress = baseAddress };

    private static IHonuaAdminOperateClient CreateOperateClient() =>
        CreateOperateClient(_ => JsonResponse(HttpStatusCode.OK, "{}"));

    private static IHonuaAdminOperateClient CreateOperateClient(Func<HttpRequestMessage, HttpResponseMessage> responder) =>
        new HonuaAdminOperateHttpClient(
            CreateHttpClient(BaseAddress, responder),
            new HonuaAdminOperateClientOptions(BaseAddress, "test-key"));

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }

    private sealed class SingleServiceDataSource(OperateServiceDetail service) : IOperateTransitionDataSource
    {
        public Task<OperateTransitionWorkspace> GetWorkspaceAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<OperateConnectionSummary?> FindConnectionAsync(string connectionId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<OperateResourceEditPreview?> FindResourceEditAsync(string resourceId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<OperateServiceDetail?> FindServiceAsync(string serviceName, CancellationToken cancellationToken = default) =>
            Task.FromResult(string.Equals(serviceName, service.Name, StringComparison.OrdinalIgnoreCase) ? service : null);
    }

    private sealed class FakeRelationshipsOperation : IConsoleLayerRelationshipsOperation
    {
        public ConsoleLayerRelationships Relationships { get; set; } = ConsoleLayerRelationships.Unbound("test");
        public Dictionary<int, ConsoleLayerRelationships> ByLayer { get; } = [];
        public Func<int, Task<ConsoleLayerRelationships>>? OnGet { get; set; }
        public ConsoleLayerForeignKeys ForeignKeys { get; set; } = ConsoleLayerForeignKeys.Unsupported();
        public IReadOnlyList<ConsoleLayerRelationship>? LastSaved { get; private set; }

        public Task<ConsoleLayerRelationships> GetRelationshipsAsync(int layerId, CancellationToken cancellationToken = default) =>
            OnGet is not null
                ? OnGet(layerId)
                : Task.FromResult(ByLayer.TryGetValue(layerId, out var relationships) ? relationships : Relationships);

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
