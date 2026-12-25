using System.Net;
using System.Text;
using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Components.Operate;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed class CatalogDeletionTests
{
    private static readonly Uri BaseAddress = new("https://honua.test");

    private const string DeletedLayerBody = """
        {"success":true,"data":{"deletedStorageLayerIds":[42],"unlinkedStorageLayerIds":[],"serviceNames":["parcels"],
         "deletedFeatureRows":3,"deletedReplicaIds":[],"deletedExportIds":[],"unpublishedExportIds":[]}}
        """;

    private const string InUseBody = """
        {"success":false,"message":"Still used by map 'county-parcels', relationship 'owners/parcel'. Remove these references first.",
         "data":{"references":[{"kind":"map","id":"item-7","name":"county-parcels"},{"kind":"relationship","id":"12","name":"owners/parcel"}]}}
        """;

    [Fact]
    public async Task DeleteLayer_SendsTheLayerDeleteAndReportsSuccess()
    {
        HttpRequestMessage? sent = null;
        var operation = new HonuaServerConsoleCatalogDeletionOperation(CreateClient(request =>
        {
            sent = request;
            return Json(HttpStatusCode.OK, DeletedLayerBody);
        }));

        var result = await operation.DeleteAsync(ConsoleCatalogDeletionTarget.Layer("conn-1", 42));

        Assert.True(result.Succeeded);
        Assert.Equal(HttpMethod.Delete, sent!.Method);
        Assert.Equal("/api/v1/admin/connections/conn-1/layers/42", sent.RequestUri!.AbsolutePath);
    }

    [Fact]
    public async Task DeleteService_EscapesTheServiceName()
    {
        string? path = null;
        var operation = new HonuaServerConsoleCatalogDeletionOperation(CreateClient(request =>
        {
            path = request.RequestUri!.AbsolutePath;
            return Json(HttpStatusCode.OK, """{"success":true,"data":{"deletedStorageLayerIds":[1],"unlinkedStorageLayerIds":[2],"deletedServiceName":"West Maui"}}""");
        }));

        var result = await operation.DeleteAsync(ConsoleCatalogDeletionTarget.Service("conn-1", "West Maui"));

        Assert.True(result.Succeeded);
        Assert.Equal("/api/v1/admin/connections/conn-1/services/West%20Maui", path);
    }

    [Fact]
    public async Task DeleteLayer_InUse_ReturnsTheReferencesAndKeepsTheLayer()
    {
        var operation = new HonuaServerConsoleCatalogDeletionOperation(CreateClient(_ => Json(HttpStatusCode.Conflict, InUseBody)));

        var result = await operation.DeleteAsync(ConsoleCatalogDeletionTarget.Layer("conn-1", 42));

        Assert.False(result.Succeeded);
        Assert.Equal("In use", result.State);
        Assert.StartsWith("Still used by map 'county-parcels'", result.Detail, StringComparison.Ordinal);
        Assert.Equal(["map", "relationship"], result.References.Select(reference => reference.Kind));
    }

    [Fact]
    public async Task DeleteLayer_ConcurrentCatalogConflict_ShowsTheServerMessage()
    {
        var operation = new HonuaServerConsoleCatalogDeletionOperation(CreateClient(_ => Json(HttpStatusCode.Conflict,
            """{"success":false,"message":"The catalog was updated concurrently. Retry the request."}""")));

        var result = await operation.DeleteAsync(ConsoleCatalogDeletionTarget.Layer("conn-1", 42));

        Assert.False(result.Succeeded);
        Assert.Empty(result.References);
        Assert.Equal("The catalog was updated concurrently. Retry the request.", result.Detail);
    }

    private static readonly HonuaAdminImportedTable ImportedRoads = new("conn-1", "honua_data", "imported_roads");

    [Fact]
    public async Task DeleteImportedTable_SendsTheTableDeleteAndReportsSuccess()
    {
        HttpRequestMessage? sent = null;
        var operation = new HonuaServerConsoleCatalogDeletionOperation(CreateClient(request =>
        {
            sent = request;
            return Json(HttpStatusCode.OK, """
                {"success":true,"message":"Table 'honua_data.imported_roads' was deleted.",
                 "data":{"schema":"honua_data","table":"imported_roads","outcome":"Deleted","references":[]}}
                """);
        }));

        var result = await operation.DeleteAsync(ConsoleCatalogDeletionTarget.Table(ImportedRoads));

        Assert.True(result.Succeeded);
        Assert.Equal("Table honua_data.imported_roads deleted.", result.Detail);
        Assert.Equal(HttpMethod.Delete, sent!.Method);
        Assert.Equal("/api/v1/admin/connections/conn-1/tables/honua_data/imported_roads", sent.RequestUri!.AbsolutePath);
    }

    [Fact]
    public async Task DeleteImportedTable_UsedByLayers_NamesEachLayer()
    {
        var operation = new HonuaServerConsoleCatalogDeletionOperation(CreateClient(_ => Json(HttpStatusCode.Conflict, """
            {"success":false,"message":"Table 'honua_data.imported_roads' is used by Layer 'Roads' (id 7). Delete those Layers first.",
             "data":{"schema":"honua_data","table":"imported_roads","outcome":"InUse","references":[{"storageLayerId":7,"layerName":"Roads"}]}}
            """)));

        var result = await operation.DeleteAsync(ConsoleCatalogDeletionTarget.Table(ImportedRoads));

        Assert.False(result.Succeeded);
        Assert.Equal("In use", result.State);
        Assert.Contains("Delete those Layers first.", result.Detail, StringComparison.Ordinal);
        var layer = Assert.Single(result.References);
        Assert.Equal(("layer", "7", "Roads"), (layer.Kind, layer.Id, layer.Name));
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "Table 'honua_data.imported_roads' was not created by an import, so it is not deleted here.", "null")]
    [InlineData(HttpStatusCode.Conflict, "An import or publish is using table 'honua_data.imported_roads'. Try again when it finishes.", "Busy")]
    [InlineData(HttpStatusCode.Conflict, "Table 'honua_data.imported_roads' is still used by other database objects.", "InUse")]
    public async Task DeleteImportedTable_Refused_ShowsTheServerMessage(HttpStatusCode status, string message, string outcome)
    {
        var data = outcome == "null"
            ? "null"
            : $$$"""{"schema":"honua_data","table":"imported_roads","outcome":"{{{outcome}}}","references":[]}""";
        var operation = new HonuaServerConsoleCatalogDeletionOperation(CreateClient(_ => Json(status,
            $$"""{"success":false,"message":"{{message}}","data":""" + data + "}")));

        var result = await operation.DeleteAsync(ConsoleCatalogDeletionTarget.Table(ImportedRoads));

        Assert.False(result.Succeeded);
        Assert.Empty(result.References);
        Assert.Equal(message, result.Detail);
    }

    [Fact]
    public async Task DeleteImportedTable_EscapesEachPathSegment()
    {
        string? path = null;
        var operation = new HonuaServerConsoleCatalogDeletionOperation(CreateClient(request =>
        {
            path = request.RequestUri!.AbsolutePath;
            return Json(HttpStatusCode.OK, """{"success":true,"data":{"schema":"Field Data","table":"Roads 2026","outcome":"Deleted","references":[]}}""");
        }));

        var result = await operation.DeleteAsync(ConsoleCatalogDeletionTarget.Table(new("conn 1", "Field Data", "Roads 2026")));

        Assert.True(result.Succeeded);
        Assert.Equal("/api/v1/admin/connections/conn%201/tables/Field%20Data/Roads%202026", path);
    }

    [Fact]
    public async Task DeleteImportedTable_Missing_SaysItMayAlreadyBeGone()
    {
        var operation = new HonuaServerConsoleCatalogDeletionOperation(CreateClient(_ => Json(HttpStatusCode.NotFound,
            """{"success":false,"message":"Table 'honua_data.imported_roads' was not found."}""")));

        var result = await operation.DeleteAsync(ConsoleCatalogDeletionTarget.Table(ImportedRoads));

        Assert.False(result.Succeeded);
        Assert.Equal("It was not found; it may already be deleted.", result.Detail);
    }

    [Fact]
    public void DataPage_DeletesAnUnpublishedTableAndKeepsTheOtherRows()
    {
        var publishing = new TableListing([
            new() { Schema = "honua_data", Table = "imported_roads", GeometryType = "LineString" },
            new() { Schema = "honua_data", Table = "imported_parks", GeometryType = "Polygon" }]);
        var deletion = new RecordingDeletion(new ConsoleCatalogDeletionResult { Succeeded = true, State = "Deleted" });
        using var ctx = CreateContext(deletion);
        ctx.AddConsoleNotifications();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton(new ConsoleAgentContextRegistry());
        ctx.Services.AddSingleton<NavigationManager>(new MountedNavigationManager("/console/", "operate/data"));
        ctx.Services.AddSingleton<IOperateTransitionDataSource>(new DatasetDataSource(connections:
            [new OperateConnectionSummary("conn-1", "primary", "postgis", "honua.db", "svc", "Connected", "just now", null)]));
        ctx.Services.AddSingleton<IServiceLayerPublishOperation>(publishing);
        var page = ctx.Render<OperateDataPage>();
        page.WaitForAssertion(() => Assert.Single(page.FindAll("tr[data-unpublished-table='honua_data.imported_roads']")));

        var row = page.Find("tr[data-unpublished-table='honua_data.imported_roads']");
        Assert.NotNull(row.QuerySelector("[data-unpublished-table-publish]"));
        page.Find("tr[data-unpublished-table='honua_data.imported_roads'] [data-catalog-delete-toggle]").Click();
        Assert.Contains("Goes: the table and every row in it.", page.Find("[data-catalog-delete-confirm]").TextContent, StringComparison.Ordinal);
        page.Find("[data-catalog-delete-accept]").Click();

        Assert.Equal(ImportedRoads, Assert.Single(deletion.Targets).ImportedTable);
        page.WaitForAssertion(() => Assert.Empty(page.FindAll("tr[data-unpublished-table='honua_data.imported_roads']")));
        Assert.Single(page.FindAll("tr[data-unpublished-table='honua_data.imported_parks']"));
        Assert.Equal("Table honua_data.imported_roads deleted.", page.Find("[data-unpublished-table-notice]").TextContent);
    }

    [Fact]
    public void Panel_TableUsedByLayers_ListsTheLayersWithoutLinks()
    {
        var deletion = new RecordingDeletion(new ConsoleCatalogDeletionResult
        {
            State = "In use",
            Detail = "Table 'honua_data.imported_roads' is used by Layer 'Roads' (id 7). Delete those Layers first.",
            References = [new HonuaAdminCatalogReference { Kind = "layer", Id = "7", Name = "Roads" }]
        });
        using var ctx = CreateContext(deletion);
        var panel = ctx.Render<CatalogDeletePanel>(parameters => parameters.Add(component => component.Subject,
            new CatalogDeletionSubject("table", "honua_data.imported_roads", "/operate/data") { Target = ConsoleCatalogDeletionTarget.Table(ImportedRoads) }));

        panel.Find("[data-catalog-delete-toggle]").Click();
        panel.Find("[data-catalog-delete-accept]").Click();

        var error = panel.Find("[data-catalog-delete-error]");
        Assert.Contains("Delete those Layers first.", error.TextContent, StringComparison.Ordinal);
        Assert.Contains("The table was kept. Delete each of these layers, then delete again:", error.TextContent, StringComparison.Ordinal);
        var layer = panel.Find("[data-catalog-reference='layer']");
        Assert.Equal("Layer Roads", layer.TextContent.Trim());
        Assert.Null(layer.QuerySelector("a"));
    }

    [Fact]
    public void Panel_ConfirmsWhatGoesAndStaysBeforeDeleting()
    {
        using var ctx = CreateContext(new RecordingDeletion(new ConsoleCatalogDeletionResult { Succeeded = true, State = "Deleted" }));
        var panel = RenderLayerPanel(ctx);

        Assert.Empty(panel.FindAll("[data-catalog-delete-confirm]"));
        panel.Find("[data-catalog-delete-toggle]").Click();

        var confirm = panel.Find("[data-catalog-delete-confirm]");
        Assert.Contains("served rows, replicas, scheduled exports, cached responses and public Exports", confirm.TextContent, StringComparison.Ordinal);
        Assert.Contains("Stays: the source table and the connection.", confirm.TextContent, StringComparison.Ordinal);
        Assert.Empty(ctx.Services.GetRequiredService<RecordingDeletion>().Targets);
    }

    [Fact]
    public void Panel_AfterDeleteReturnsToTheService()
    {
        var deletion = new RecordingDeletion(new ConsoleCatalogDeletionResult { Succeeded = true, State = "Deleted" });
        using var ctx = CreateContext(deletion);
        var panel = RenderLayerPanel(ctx);

        panel.Find("[data-catalog-delete-toggle]").Click();
        panel.Find("[data-catalog-delete-accept]").Click();

        Assert.Equal(42, Assert.Single(deletion.Targets).StorageLayerId);
        Assert.EndsWith("/operate/services/parcels/settings", ctx.Services.GetRequiredService<NavigationManager>().Uri, StringComparison.Ordinal);
    }

    [Fact]
    public void Panel_InUse_ListsEachReferenceWithALinkToItsItem()
    {
        var deletion = new RecordingDeletion(new ConsoleCatalogDeletionResult
        {
            State = "In use",
            Detail = "Still used by map 'county-parcels'.",
            References =
            [
                new HonuaAdminCatalogReference { Kind = "map", Id = "item-7", Name = "county-parcels" },
                new HonuaAdminCatalogReference { Kind = "relationship", Id = "12", Name = "owners/parcel" },
            ]
        });
        using var ctx = CreateContext(deletion);
        var panel = RenderLayerPanel(ctx);

        panel.Find("[data-catalog-delete-toggle]").Click();
        panel.Find("[data-catalog-delete-accept]").Click();

        var map = panel.Find("[data-catalog-reference='map'] a");
        Assert.Equal("Map county-parcels", map.TextContent);
        Assert.Equal("/catalog/item-7", map.GetAttribute("href"));
        Assert.Equal("Relationship owners/parcel", panel.Find("[data-catalog-reference='relationship']").TextContent.Trim());
        Assert.Contains("The layer was kept", panel.Find("[data-catalog-delete-error]").TextContent, StringComparison.Ordinal);
        Assert.EndsWith("/", ctx.Services.GetRequiredService<NavigationManager>().Uri, StringComparison.Ordinal);
    }

    [Fact]
    public void Panel_UnsupportedServer_ShowsANeutralState()
    {
        using var ctx = CreateContext(new RecordingDeletion(new ConsoleCatalogDeletionResult
        {
            State = "Unsupported",
            Detail = "This server does not support deleting layers."
        }));
        var panel = RenderLayerPanel(ctx);

        panel.Find("[data-catalog-delete-toggle]").Click();
        panel.Find("[data-catalog-delete-accept]").Click();

        var state = panel.Find("[data-catalog-delete-error]");
        Assert.Contains("console-state-neutral", state.ClassName, StringComparison.Ordinal);
        Assert.Equal("status", state.GetAttribute("role"));
    }

    [Fact]
    public void Panel_WithoutAConnection_ExplainsWhyItCannotDelete()
    {
        using var ctx = CreateContext(new RecordingDeletion(new ConsoleCatalogDeletionResult()));
        var panel = ctx.Render<CatalogDeletePanel>(parameters => parameters.Add(component => component.Subject,
            new CatalogDeletionSubject("service", "Parcels", "/operate/services") { UnavailableReason = "No connection was reported." }));

        Assert.Empty(panel.FindAll("[data-catalog-delete-toggle]"));
        Assert.Equal("No connection was reported.", panel.Find("[data-catalog-delete-unavailable]").TextContent);
    }

    private static IRenderedComponent<CatalogDeletePanel> RenderLayerPanel(BunitContext ctx) =>
        ctx.Render<CatalogDeletePanel>(parameters => parameters.Add(component => component.Subject,
            new CatalogDeletionSubject("layer", "Parcels", "/operate/services/parcels/settings")
            {
                Target = ConsoleCatalogDeletionTarget.Layer("conn-1", 42)
            }));

    private static BunitContext CreateContext(RecordingDeletion deletion)
    {
        var ctx = new BunitContext();
        ctx.Services.AddSingleton(deletion);
        ctx.Services.AddSingleton<IConsoleCatalogDeletionOperation>(deletion);
        return ctx;
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static IHonuaAdminOperateClient CreateClient(Func<HttpRequestMessage, HttpResponseMessage> responder)
    {
        var httpClient = new HttpClient(new StubHandler(responder)) { BaseAddress = BaseAddress };
        return new HonuaAdminOperateHttpClient(httpClient, new HonuaAdminOperateClientOptions(BaseAddress, "test-key"));
    }

    private sealed class RecordingDeletion(ConsoleCatalogDeletionResult result) : IConsoleCatalogDeletionOperation
    {
        public List<ConsoleCatalogDeletionTarget> Targets { get; } = [];

        public Task<ConsoleCatalogDeletionResult> DeleteAsync(ConsoleCatalogDeletionTarget target, CancellationToken cancellationToken = default)
        {
            Targets.Add(target);
            return Task.FromResult(result);
        }
    }

    private sealed class TableListing(IReadOnlyList<ServiceLayerPublishTable> tables) : IServiceLayerPublishOperation
    {
        public Task<ServiceLayerPublishResult> PublishAsync(ServiceLayerPublishCommand command, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ServiceLayerPublishResult { State = "Unavailable" });

        public Task<ServiceLayerTableList> ListTablesAsync(string connectionId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ServiceLayerTableList(tables));
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}
