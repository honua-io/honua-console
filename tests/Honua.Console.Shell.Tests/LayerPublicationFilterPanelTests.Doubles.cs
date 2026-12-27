using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Components.Operate;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Tests;

public sealed partial class LayerPublicationFilterPanelTests
{
    private static IRenderedComponent<LayerPublicationFilterPanel> RenderPanel(BunitContext ctx, IReadOnlyList<OperateLayerExposure> exposures) =>
        ctx.Render<LayerPublicationFilterPanel>(p => p
            .Add(c => c.StorageLayerId, 5)
            .Add(c => c.Exposures, exposures));

    private static BunitContext CreateContext(
        IHonuaPublicationFilterClient filterClient,
        IHonuaDiscoveryMetadataClient discoveryClient,
        IConsoleLayerFilterOperation? datasetFilter = null)
    {
        var ctx = new BunitContext();
        ctx.JSInterop.SetupModule("./_content/Honua.Console.Shell/console-confirm-dialog.js").Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton(filterClient);
        ctx.Services.AddSingleton(discoveryClient);
        if (datasetFilter is not null) ctx.Services.AddSingleton(datasetFilter);
        return ctx;
    }

    private sealed class StubDiscoveryClient : IHonuaDiscoveryMetadataClient
    {
        private readonly DiscoveryPublicationImpact[] _publications;
        private readonly string? _error;

        public StubDiscoveryClient(params DiscoveryPublicationImpact[] publications) => _publications = publications;

        public StubDiscoveryClient(string error)
        {
            _publications = [];
            _error = error;
        }

        public Task<HonuaAdminEndpointResult<DiscoveryMetadataResponse>> ReadDiscoveryAsync(
            DiscoveryMetadataAddress address, CancellationToken cancellationToken = default) =>
            Task.FromResult(_error is not null
                ? HonuaAdminEndpointResult<DiscoveryMetadataResponse>.FromIssue(new HonuaAdminEndpointIssue("Unavailable", "GET", _error, 503))
                : HonuaAdminEndpointResult<DiscoveryMetadataResponse>.FromData(new DiscoveryMetadataResponse
                {
                    Etag = "\"v1\"",
                    EntityId = "5",
                    AffectedPublications = _publications,
                }));

        public Task<HonuaAdminEndpointResult<DiscoveryMetadataResponse>> UpdateDiscoveryAsync(
            DiscoveryMetadataAddress address, DiscoveryMetadataUpdateRequest request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class StubPublicationFilterClient : IHonuaPublicationFilterClient
    {
        public HonuaAdminEndpointResult<HonuaAdminPublicationFilterResponse> GetResult { get; init; } =
            HonuaAdminEndpointResult<HonuaAdminPublicationFilterResponse>.FromIssue(
                new HonuaAdminEndpointIssue("Unavailable", "GET", "Not configured."));

        public Func<string, Task<HonuaAdminEndpointResult<HonuaAdminPublicationFilterResponse>>>? GetHandler { get; init; }

        public Func<string, HonuaAdminLayerFilterUpdate, HonuaAdminEndpointResult<HonuaAdminPublicationFilterResponse>>? UpdateHandler { get; init; }

        public List<(string LayerId, HonuaAdminLayerFilterUpdate Request)> Updates { get; } = [];

        public Task<HonuaAdminEndpointResult<HonuaAdminPublicationFilterResponse>> GetPublicationFilterAsync(
            string layerId, CancellationToken cancellationToken = default) =>
            GetHandler is not null ? GetHandler(layerId) : Task.FromResult(GetResult);

        public Task<HonuaAdminEndpointResult<HonuaAdminPublicationFilterResponse>> UpdatePublicationFilterAsync(
            string layerId, HonuaAdminLayerFilterUpdate request, CancellationToken cancellationToken = default)
        {
            Updates.Add((layerId, request));
            return Task.FromResult(UpdateHandler is not null
                ? UpdateHandler(layerId, request)
                : HonuaAdminEndpointResult<HonuaAdminPublicationFilterResponse>.FromIssue(
                    new HonuaAdminEndpointIssue("Unavailable", "PUT", "Not configured.")));
        }
    }

    private sealed class StubDatasetFilterOp(string? expression, string? language) : IConsoleLayerFilterOperation
    {
        public Task<ConsoleLayerFilter> GetFilterAsync(int layerId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ConsoleLayerFilter
            {
                Bound = true,
                LayerId = layerId,
                HasFilter = expression is not null,
                Expression = expression ?? string.Empty,
                Language = language ?? "arcgis-sql",
            });

        public Task<ConsoleSetLayerFilterResult> SaveFilterAsync(int layerId, ConsoleLayerFilterDraft draft, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ConsoleSetLayerFilterResult> ClearFilterAsync(int layerId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class FailingDatasetFilterOp(string detail) : IConsoleLayerFilterOperation
    {
        public Task<ConsoleLayerFilter> GetFilterAsync(int layerId, CancellationToken cancellationToken = default) =>
            Task.FromResult(ConsoleLayerFilter.Unbound(detail));

        public Task<ConsoleSetLayerFilterResult> SaveFilterAsync(int layerId, ConsoleLayerFilterDraft draft, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ConsoleSetLayerFilterResult> ClearFilterAsync(int layerId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class RecordingHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            respond(request);
    }
}
