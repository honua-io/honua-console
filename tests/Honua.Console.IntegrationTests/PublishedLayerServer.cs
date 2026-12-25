using System.Net;
using System.Net.Http.Json;
using Honua.Console.Contracts;
using Honua.Sdk.Admin.Models;

namespace Honua.Console.IntegrationTests;

// Knows a layer by its server-wide id and its position in its service, and a service by its id and its name.
// It lists layers only for the exact stored name of a service, and it lists services without their ids.
internal sealed class PublishedLayerServer : UnusedAdminOperateClient
{
    private static readonly HonuaAdminEndpointIssue Unreachable = new("Unavailable", "admin", "The server could not be reached.");
    private readonly List<(string Id, string Name)> _services = [];
    private readonly List<(HonuaAdminPublishedLayerSummary Layer, string Field)> _layers = [];

    public bool RefuseServices { get; set; }

    public bool RefuseContent { get; set; }

    public bool RefuseConnections { get; set; }

    public bool RefuseLayers { get; set; }

    public List<int> FieldReads { get; } = [];

    // Holds back the answer to reading the fields of the layer with this server-wide id.
    public (int LayerId, Task Until) HeldFields { get; set; } = (-1, Task.CompletedTask);

    public void AddService(string id, string name) => _services.Add((id, name));

    public void Publish((int Id, string Service, int Position) layer, string field) => _layers.Add((
        new HonuaAdminPublishedLayerSummary
        {
            LayerId = layer.Id,
            ServiceLayerIndex = layer.Position,
            ServiceName = layer.Service,
            LayerName = $"Layer of {field}"
        },
        field));

    public HonuaConsoleContentHttpClient Content() =>
        new(new HttpClient(new ContentRoute(this)), new HonuaConsoleContentClientOptions(BaseUri));

    public override Task<HonuaAdminEndpointResult<HonuaAdminServicePage>> ListServicesAsync(
        HonuaAdminCatalogQuery query, CancellationToken cancellationToken = default)
    {
        if (RefuseServices)
        {
            return Task.FromResult(HonuaAdminEndpointResult<HonuaAdminServicePage>.FromIssue(Unreachable));
        }

        var services = _services
            .Where(service => service.Name.Contains(query.NameQuery ?? "", StringComparison.OrdinalIgnoreCase))
            .Select(service => new ServiceSummary { ServiceName = service.Name })
            .ToArray();
        return Task.FromResult(HonuaAdminEndpointResult<HonuaAdminServicePage>.FromData(
            new() { Items = services, Page = query.Page, PageSize = query.PageSize, Total = services.Length }));
    }

    public override Task<HonuaAdminEndpointResult<HonuaAdminConnectionSummary[]>> ListConnectionsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(RefuseConnections
            ? HonuaAdminEndpointResult<HonuaAdminConnectionSummary[]>.FromIssue(Unreachable)
            : HonuaAdminEndpointResult<HonuaAdminConnectionSummary[]>.FromData([new() { Name = "first" }, new() { Name = "second" }]));

    public override Task<HonuaAdminEndpointResult<HonuaAdminLayerPage>> ListConnectionLayersAsync(
        string connectionId, HonuaAdminLayerListRequest request, CancellationToken cancellationToken = default)
    {
        if (RefuseLayers && connectionId == "second")
        {
            return Task.FromResult(HonuaAdminEndpointResult<HonuaAdminLayerPage>.FromIssue(Unreachable));
        }

        var layers = connectionId == "first"
            ? _layers.Select(published => published.Layer).Where(layer => layer.ServiceName == request.ServiceName).ToArray()
            : [];
        return Task.FromResult(HonuaAdminEndpointResult<HonuaAdminLayerPage>.FromData(
            new() { Items = layers, Page = request.Page.Page, PageSize = request.Page.PageSize, Total = layers.Length }));
    }

    public override async Task<HonuaAdminEndpointResult<HonuaAdminLayerFields>> GetLayerFieldsAsync(int layerId, CancellationToken cancellationToken = default)
    {
        FieldReads.Add(layerId);
        if (layerId == HeldFields.LayerId)
        {
            await HeldFields.Until;
        }

        var fields = _layers.Where(published => published.Layer.LayerId == layerId)
            .Select(published => new HonuaAdminLayerField { Name = published.Field, Type = "esriFieldTypeString" })
            .ToArray();
        return HonuaAdminEndpointResult<HonuaAdminLayerFields>.FromData(new() { LayerId = layerId, Fields = fields });
    }

    private HttpResponseMessage AnswerContent(string id)
    {
        if (RefuseContent)
        {
            return new HttpResponseMessage(HttpStatusCode.Forbidden);
        }

        var service = _services.Find(service => service.Id == id);
        return service.Id is null
            ? new HttpResponseMessage(HttpStatusCode.NotFound)
            : new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { success = true, data = new { id = service.Id, name = service.Name, itemType = "service" } })
            };
    }

    private sealed class ContentRoute(PublishedLayerServer server) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            request.RequestUri!.AbsolutePath.Split('/') is ["", "api", "v1", "console", "content", var id]
                ? Task.FromResult(server.AnswerContent(Uri.UnescapeDataString(id)))
                : throw new NotSupportedException(request.RequestUri.AbsolutePath);
    }
}
