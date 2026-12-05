using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.Shell.Tests;

internal sealed class OperationsStubHealthSource(OpsHealthView view) : IOpsHealthDataSource
{
    public Task<OperateSectionResult<OpsHealthView>> GetSnapshotAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(OperateSectionResult<OpsHealthView>.Allowed(view));

    public Task<OperateSectionResult<OpsHealthTrendView>> GetHistoryAsync(
        OpsHealthTrendRangeSelection selection, CancellationToken cancellationToken = default) =>
        Task.FromResult(OperateSectionResult<OpsHealthTrendView>.Denied(OperateSectionStatus.Unsupported, "Not supported."));
}

internal sealed class OperationsStubMetricsSource(OperateMetricsSnapshot snapshot) : IOperateMetricsDataSource
{
    public Task<OperateMetricsSnapshot> GetSnapshotAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(snapshot);
}

internal sealed class OperationsStubShareClient(HonuaConsoleShareProjection projection) : IHonuaConsoleShareClient
{
    public Uri BaseUri { get; } = new("https://server.example");

    private static Task<HonuaAdminEndpointResult<T>> Ok<T>(T value) =>
        Task.FromResult(HonuaAdminEndpointResult<T>.FromData(value));

    public Task<HonuaAdminEndpointResult<HonuaConsoleShareProjection>> GetShareAsync(string itemId, CancellationToken cancellationToken = default) =>
        Ok(projection);

    public Task<HonuaAdminEndpointResult<HonuaConsoleShareProjection>> UpdateAccessTierAsync(string itemId, HonuaUpdateShareAccessRequest request, CancellationToken cancellationToken = default) =>
        Ok(projection);

    public Task<HonuaAdminEndpointResult<HonuaConsoleShareDependencyClosure>> PreviewDependenciesAsync(string itemId, string targetTier, CancellationToken cancellationToken = default) =>
        Ok(new HonuaConsoleShareDependencyClosure { ItemId = itemId, TargetTier = targetTier, IsCompatible = true, Conflicts = [] });

    public Task<HonuaAdminEndpointResult<HonuaConsolePublicLinkList>> ListPublicLinksAsync(string itemId, CancellationToken cancellationToken = default) =>
        Ok(new HonuaConsolePublicLinkList { ItemId = itemId });

    public Task<HonuaAdminEndpointResult<HonuaConsolePublicLinkToken>> MintPublicLinkAsync(string itemId, HonuaMintPublicLinkRequest request, CancellationToken cancellationToken = default) =>
        Ok(new HonuaConsolePublicLinkToken { TokenId = "tok", ItemId = itemId });

    public Task<HonuaAdminEndpointResult<HonuaConsoleShareCommandAck>> RevokePublicLinkAsync(string itemId, string tokenId, CancellationToken cancellationToken = default) =>
        Ok(new HonuaConsoleShareCommandAck());

    public Task<HonuaAdminEndpointResult<HonuaConsoleShareProjection>> SetEmbedAsync(string itemId, HonuaSetEmbedRequest request, CancellationToken cancellationToken = default) =>
        Ok(projection);

    public Task<HonuaAdminEndpointResult<HonuaConsoleEmbedToken>> MintEmbedTokenAsync(string itemId, HonuaMintEmbedTokenRequest request, CancellationToken cancellationToken = default) =>
        Ok(new HonuaConsoleEmbedToken { TokenId = "emb", ItemId = itemId, Audience = request.Audience });
}

internal sealed class OperationsStubCatalogClient : IConsoleCatalogClient
{
    public List<CatalogListRequest> Requests { get; } = [];

    public Task<CatalogSearchResult> SearchAsync(CatalogListRequest request, CatalogReadContext context, CancellationToken cancellationToken = default)
    {
        Requests.Add(request);
        return Task.FromResult(new CatalogSearchResult(
            [new ConsoleContentSummary { Id = "item-1", Title = "Maui Parcels", Type = "map", Owner = "admin" }],
            new Dictionary<string, int>(StringComparer.Ordinal) { ["map"] = 1 },
            request));
    }

    public Task<CatalogItemReadResult> GetCatalogItemAsync(string idOrSlug, CatalogReadContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(CatalogItemReadResult.Denied(CatalogReadStatus.Missing, "Not found"));

    public Task<CatalogItemReadResult> GetOpenDataItemAsync(string idOrSlug, CancellationToken cancellationToken = default) =>
        Task.FromResult(CatalogItemReadResult.Denied(CatalogReadStatus.Missing, "Not found"));

    public Task<CatalogSearchResult> ListOpenDataItemsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new CatalogSearchResult([], new Dictionary<string, int>(StringComparer.Ordinal), new CatalogListRequest()));

    public Task<MapReadResult> GetMapAsync(string mapId, CatalogReadContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(MapReadResult.Denied(CatalogReadStatus.Missing, "Not found"));

    public Task<MapReadResult> GetDraftMapAsync(string sourceItemId, CatalogReadContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(MapReadResult.Denied(CatalogReadStatus.Missing, "Not found"));

    public Task<MapReadResult> AuthorizeEmbedAsync(string mapId, EmbedRouteOptions options, CancellationToken cancellationToken = default) =>
        Task.FromResult(MapReadResult.Denied(CatalogReadStatus.Missing, "Not found"));
}

internal sealed class OperationsAuthenticatedCatalogResolver : IConsoleCatalogReadContextResolver
{
    public Task<CatalogReadContext> ResolveAsync(string? publicLinkToken, CancellationToken cancellationToken = default) =>
        Task.FromResult(CatalogReadContext.Authenticated);
}

internal sealed class OperationsStubSupportClient : IConsoleSupportTicketClient
{
    public Task<SupportTicketResult> CreateTicketAsync(CreateSupportTicketRequest request, CancellationToken cancellationToken = default) =>
        Task.FromResult(SupportTicketResult.Denied(OperateSectionStatus.Unavailable, "Offline"));

    public Task<SupportTicketResult> GetTicketAsync(string ticketId, CancellationToken cancellationToken = default) =>
        Task.FromResult(SupportTicketResult.Denied(OperateSectionStatus.Unavailable, "Offline"));
}

internal sealed class OperationsNoopDeflectionLog : IConsoleSupportDeflectionLog
{
    public void Deflected(SupportDeflectionActivity activity) { }
    public void ProceededToTicket(SupportDeflectionActivity activity, string ticketId) { }
}

internal sealed class OperationsNoNetworkHandler : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("No network calls expected.");
}

internal sealed class OperationsEmptyKnowledgeBase : IConsoleSupportKnowledgeBase
{
    public bool IsLoaded => false;
    public int RecordCount => 0;
    public IReadOnlyList<SupportKbMatch> Search(string query, int limit = 3) => [];
}

internal sealed class OperationsAlertRuleStubHandler : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri?.AbsolutePath ?? string.Empty;
        var json = path.EndsWith("/health", StringComparison.Ordinal)
            ? """{"success":true,"data":{"ruleId":42,"activeIncidentCount":0,"deliveryFailureCount":0,"deliveryChannels":[],"recentTriggers":[]}}"""
            : path.EndsWith("/test", StringComparison.Ordinal)
                ? """{"success":true,"data":{"isValid":true,"errors":[],"warnings":[],"deliveryChannels":[]}}"""
                : """{"success":true,"data":{"ruleId":42,"serviceId":"parcels","layerId":0,"ruleName":"Slow tile responses","triggerType":"threshold","conditionsJson":"{\"field\":\"tile_p95\",\"operator\":\"custom_op\",\"value\":500}","cooldownSeconds":300,"severity":"warning","channels":["ops@example.com"],"isActive":false}}""";
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        });
    }
}

internal sealed class OperationsStyleStubHandler : HttpMessageHandler
{
    private static readonly string ImpactJson =
        $$"""{"styleId":"parcels","styleVersion":1,"etag":"\"v1\"","contentHash":"{{new string('a', 64)}}","impactHash":"{{new string('b', 64)}}","associations":[],"consumers":[],"impactComplete":true}""";

    private const string StyleJson =
        """{"version":8,"layers":[{"id":"parcels","type":"fill","paint":{"fill-color":"#0f766e","fill-outline-color":"#134e4a","fill-opacity":0.75}}]}""";

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        request.Options.Set(ConsoleAuthorityRequestOptions.Resolved, "operator-binding");
        var isImpact = request.RequestUri?.AbsolutePath.EndsWith("/impact", StringComparison.Ordinal) == true;
        var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(isImpact ? ImpactJson : StyleJson, Encoding.UTF8, "application/json")
        };
        response.Headers.ETag = new EntityTagHeaderValue("\"v1\"");
        return Task.FromResult(response);
    }
}

internal sealed class OperationsStaticAuthorityValidator : IConsoleAuthorityBindingValidator
{
    public Task<bool> IsCurrentAsync(string binding, CancellationToken cancellationToken = default) =>
        Task.FromResult(binding == "operator-binding");

    public Task<string?> CaptureAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<string?>("operator-binding");
}

internal sealed class OperationsEmptyReleaseClient : IConsoleGitOpsReleaseClient
{
    public Task<OperateSectionResult<IReadOnlyList<GitOpsReleaseProposal>>> GetReleaseProposalsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(OperateSectionResult<IReadOnlyList<GitOpsReleaseProposal>>.Allowed([]));

    public Task<OperateSectionResult<GitOpsReleaseProposal>> GetReleaseProposalAsync(string releasePackageId, CancellationToken cancellationToken = default) =>
        Task.FromResult(OperateSectionResult<GitOpsReleaseProposal>.Denied(OperateSectionStatus.Unavailable, "n/a"));

    public Task<OperateSectionResult<GitOpsReleaseDetail>> GetReleaseDetailAsync(string releasePackageId, CancellationToken cancellationToken = default) =>
        Task.FromResult(OperateSectionResult<GitOpsReleaseDetail>.Denied(OperateSectionStatus.Unavailable, "n/a"));

    public Task<OperateSectionResult<GitOpsCoordinatedRelease>> GetCoordinatedReleaseAsync(string releasePackageId, CancellationToken cancellationToken = default) =>
        Task.FromResult(OperateSectionResult<GitOpsCoordinatedRelease>.Denied(OperateSectionStatus.Unavailable, "n/a"));
}
