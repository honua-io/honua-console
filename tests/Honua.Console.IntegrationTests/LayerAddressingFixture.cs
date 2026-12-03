using System.Net;
using System.Text;
using Honua.Console.Contracts;

namespace Honua.Console.IntegrationTests;

// One connection, one service "parcels" with two layers whose storage ids (global, from 1) and
// service layer indexes (per service, from 0) differ, the way a server allocates them.
internal sealed class LayerAddressingFixture : HttpMessageHandler
{
    public const string ConnectionId = "11111111-1111-1111-1111-111111111111";
    public const string ServiceName = "parcels";
    public const int FirstStorageLayerId = 11;
    public const int FirstServiceLayerIndex = 0;
    public const int SecondStorageLayerId = 12;
    public const int SecondServiceLayerIndex = 1;

    private static readonly Uri BaseAddress = new("https://honua.test");
    private readonly List<(HttpMethod Method, string PathAndQuery)> _requests = [];
    private readonly object _gate = new();

    public static string FirstLayerResourceId => $"{ConnectionId}-layer-{FirstStorageLayerId}";

    public IReadOnlyList<(HttpMethod Method, string PathAndQuery)> Requests
    {
        get { lock (_gate) return _requests.ToArray(); }
    }

    public IHonuaAdminOperateClient CreateClient() =>
        new HonuaAdminOperateHttpClient(new HttpClient(this) { BaseAddress = BaseAddress },
            new HonuaAdminOperateClientOptions(BaseAddress, "test-key"));

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var key = request.RequestUri!.PathAndQuery;
        lock (_gate) _requests.Add((request.Method, key));
        return Task.FromResult(Respond(request.Method, key));
    }

    private static HttpResponseMessage Respond(HttpMethod method, string pathAndQuery)
    {
        if (method == HttpMethod.Put && pathAndQuery.EndsWith("/metadata", StringComparison.Ordinal))
            return Json("""{"success":true,"data":{"layerId":0,"layerName":"Parcels"}}""");
        return pathAndQuery switch
        {
            "/api/v1/admin/connections/" => Json($$$"""
                {"success":true,"data":[{"connectionId":"{{{ConnectionId}}}","name":"County","host":"db","databaseName":"honua","provider":"PostgreSQL/PostGIS"}]}
                """),
            "/api/v1/admin/services/?page=1&pageSize=100" => Json($$$"""
                {"success":true,"data":{"items":[{"serviceName":"{{{ServiceName}}}","layerCount":2,"enabledProtocols":["FeatureServer"]}],"page":1,"pageSize":100,"total":1,"layerTotal":2}}
                """),
            $"/api/v1/admin/connections/{ConnectionId}/layers/?page=1&pageSize=100" => Json(
                """{"success":true,"data":{"items":[],"page":1,"pageSize":100,"total":0}}"""),
            $"/api/v1/admin/connections/{ConnectionId}/layers/?page=1&pageSize=100&serviceName={ServiceName}" => Json($$$"""
                {"success":true,"data":{"items":[
                  {"storageLayerId":{{{FirstStorageLayerId}}},"serviceLayerIndex":{{{FirstServiceLayerIndex}}},"layerName":"Parcels","schema":"public","table":"parcels","geometryType":"Polygon","serviceName":"{{{ServiceName}}}","enabled":true},
                  {"storageLayerId":{{{SecondStorageLayerId}}},"serviceLayerIndex":{{{SecondServiceLayerIndex}}},"layerName":"Addresses","schema":"public","table":"addresses","geometryType":"Point","serviceName":"{{{ServiceName}}}","enabled":true}
                ],"page":1,"pageSize":100,"total":2}}
                """),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound)
            {
                Content = new StringContent("""{"success":false,"message":"not found"}""", Encoding.UTF8, "application/json")
            }
        };
    }

    private static HttpResponseMessage Json(string json) =>
        new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
}
