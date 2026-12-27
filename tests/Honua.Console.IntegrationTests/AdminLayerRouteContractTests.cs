using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Honua.Console.Contracts;

namespace Honua.Console.IntegrationTests;

// Every admin route that addresses a layer, as honua-server registers it, against what the Console sends.
// {storageLayerId} is the global storage id; {serviceLayerIndex} is the layer's position in its service.
public sealed class AdminLayerRouteContractTests
{
    private const int StorageLayerId = 11;
    private static readonly ServiceLayerIndex Index = new(0);
    private static readonly Uri BaseAddress = new("https://honua.test");

    public static TheoryData<string, string> Routes() => new()
    {
        { "PUT /api/v1/admin/services/{serviceName}/layers/{serviceLayerIndex}/metadata", "metadata" },
        { "GET /api/v1/admin/services/{serviceName}/layers/{serviceLayerIndex}/protocols", "protocols" },
        { "PUT /api/v1/admin/services/{serviceName}/layers/{serviceLayerIndex}/protocols", "protocols-update" },
        { "PUT /api/v1/admin/connections/{id}/layers/{storageLayerId}/enabled", "enabled" },
        { "GET /api/v1/admin/metadata/layers/{storageLayerId}/fields", "fields" },
        { "PUT /api/v1/admin/metadata/layers/{storageLayerId}/fields", "fields-update" },
        { "GET /api/v1/admin/metadata/layers/{storageLayerId}/filter", "filter" },
        { "PUT /api/v1/admin/metadata/layers/{storageLayerId}/filter", "filter-update" },
        { "GET /api/v1/admin/metadata/published-layers/{layerId}/filter", "publication-filter" },
        { "PUT /api/v1/admin/metadata/published-layers/{layerId}/filter", "publication-filter-update" },
        { "GET /api/v1/admin/metadata/layers/{storageLayerId}/relationships", "relationships" },
        { "PUT /api/v1/admin/metadata/layers/{storageLayerId}/relationships", "relationships-update" },
        { "GET /api/v1/admin/metadata/layers/{storageLayerId}/popup-info", "popup-info" },
        { "PUT /api/v1/admin/metadata/layers/{storageLayerId}/popup-info", "popup-info-update" },
        { "GET /api/v1/admin/metadata/layers/{storageLayerId}/drawing-info", "drawing-info" },
        { "PUT /api/v1/admin/metadata/layers/{storageLayerId}/drawing-info", "drawing-info-update" },
        { "GET /api/v1/admin/metadata/layers/{storageLayerId}/style", "style" },
        { "GET /api/v1/admin/metadata/layers/{storageLayerId}/discovery", "discovery" },
    };

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task ConsoleCall_PutsTheIdentifierTheServerRouteNames(string serverRoute, string call)
    {
        var handler = new RecordingHandler("""{"success":true,"data":{}}""");
        var client = new HonuaAdminOperateHttpClient(new HttpClient(handler) { BaseAddress = BaseAddress },
            new HonuaAdminOperateClientOptions(BaseAddress, "test-key"));

        await Invoke(client, call);

        var sent = Assert.Single(handler.Requests);
        Assert.Matches(RouteMatcher(serverRoute), $"{sent.Method} {sent.RequestUri!.AbsolutePath}");
    }

    private static Task Invoke(HonuaAdminOperateHttpClient client, string call) => call switch
    {
        "metadata" => client.UpdateServiceLayerMetadataAsync(new HonuaAdminServiceLayer("parcels", Index), new HonuaAdminUpdateLayerMetadataRequest()),
        "protocols" => client.GetLayerProtocolsAsync("parcels", Index),
        "protocols-update" => client.UpdateLayerProtocolsAsync(new HonuaAdminLayerProtocolsTarget("parcels", Index), new HonuaAdminUpdateLayerProtocolsRequest { DisabledProtocols = ["Wfs20"] }),
        "enabled" => client.SetLayerEnabledAsync("connection", StorageLayerId, enabled: true),
        "fields" => client.GetLayerFieldsAsync(StorageLayerId),
        "fields-update" => client.UpdateLayerFieldsAsync(StorageLayerId, new HonuaAdminLayerFieldsUpdate()),
        "filter" => client.GetLayerFilterAsync(StorageLayerId),
        "filter-update" => client.UpdateLayerFilterAsync(StorageLayerId, new HonuaAdminLayerFilterUpdate()),
        "publication-filter" => client.GetPublicationFilterAsync("pub-layer-1"),
        "publication-filter-update" => client.UpdatePublicationFilterAsync("pub-layer-1", new HonuaAdminLayerFilterUpdate()),
        "relationships" => client.GetLayerRelationshipsAsync(StorageLayerId),
        "relationships-update" => client.UpdateLayerRelationshipsAsync(StorageLayerId, new HonuaAdminLayerRelationshipsUpdate()),
        "popup-info" => client.GetLayerPopupInfoAsync(StorageLayerId),
        "popup-info-update" => client.UpdateLayerPopupInfoAsync(StorageLayerId, null),
        "drawing-info" => client.GetLayerDrawingInfoAsync(StorageLayerId),
        "drawing-info-update" => client.UpdateLayerDrawingInfoAsync(StorageLayerId, null),
        "style" => client.GetLayerStyleAsync(StorageLayerId),
        "discovery" => client.ReadDiscoveryAsync(DiscoveryMetadataAddress.ForLayer(StorageLayerId)),
        _ => throw new ArgumentOutOfRangeException(nameof(call), call, null)
    };

    private static Regex RouteMatcher(string serverRoute)
    {
        var pattern = Regex.Escape(serverRoute)
            .Replace(@"\{storageLayerId}", StorageLayerId.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace(@"\{serviceLayerIndex}", Index.ToString(), StringComparison.Ordinal);
        return new Regex("^" + Regex.Replace(pattern, @"\\\{[A-Za-z]+}", "[^/]+") + "$", RegexOptions.CultureInvariant);
    }

    private sealed class RecordingHandler(string json) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
        }
    }
}
