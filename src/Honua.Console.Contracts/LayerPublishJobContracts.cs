using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Honua.Sdk.Admin.Models;

namespace Honua.Console.Contracts;

// The server answers 202 with this body when it queues a large publish instead of finishing it in the request.
public sealed record HonuaAdminLayerPublishQueued
{
    public string JobId { get; init; } = string.Empty;

    public long RowsTotal { get; init; }
}

public sealed record HonuaAdminLayerPublishJob
{
    public const string Completed = "Completed";
    public const string Failed = "Failed";
    public const string Cancelled = "Cancelled";

    public string JobId { get; init; } = string.Empty;

    // Queued, Processing, Completed, Failed or Cancelled.
    public string Status { get; init; } = string.Empty;

    public long RowsMaterialized { get; init; }

    public long RowsTotal { get; init; }

    [JsonPropertyName("storageLayerId")]
    public int? StorageLayerId { get; init; }

    public string? ErrorMessage { get; init; }
}

// Exactly one member is set: the layer when the server published it in the request, or the queued job.
public sealed record HonuaAdminLayerPublishOutcome
{
    public HonuaAdminPublishedLayerSummary? Layer { get; init; }

    public HonuaAdminLayerPublishQueued? Queued { get; init; }
}

public sealed partial class HonuaAdminOperateHttpClient
{
    public Task<HonuaAdminEndpointResult<HonuaAdminLayerPublishJob>> GetLayerPublishJobAsync(
        string connectionId,
        string jobId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionId);
        ArgumentException.ThrowIfNullOrWhiteSpace(jobId);

        return GetEnvelopeAsync<HonuaAdminLayerPublishJob>(
            $"/api/v1/admin/connections/{Uri.EscapeDataString(connectionId)}/layers/jobs/{Uri.EscapeDataString(jobId)}",
            "GET /api/v1/admin/connections/{id}/layers/jobs/{jobId}",
            cancellationToken);
    }

    public Task<HonuaAdminEndpointResult<HonuaAdminLayerPublishOutcome>> PublishLayerAsync(
        string connectionId,
        PublishLayerRequest request,
        CancellationToken cancellationToken = default) => PublishLayerCoreAsync(connectionId, request, null, cancellationToken);

    public Task<HonuaAdminEndpointResult<HonuaAdminLayerPublishOutcome>> PublishLayerBoundAsync(
        string connectionId, PublishLayerRequest request, string authorityBinding, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(authorityBinding);
        return PublishLayerCoreAsync(connectionId, request, authorityBinding, cancellationToken);
    }

    private Task<HonuaAdminEndpointResult<HonuaAdminLayerPublishOutcome>> PublishLayerCoreAsync(
        string connectionId, PublishLayerRequest request, string? authorityBinding, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionId);
        ArgumentNullException.ThrowIfNull(request);

        return _transport.SendAsync(
            new AdminEndpointCall<HonuaAdminLayerPublishOutcome>(
                () =>
                {
                    var message = Request(HttpMethod.Post, $"/api/v1/admin/connections/{Uri.EscapeDataString(connectionId)}/layers/",
                        JsonContent.Create(request, options: PublishingJsonOptions));
                    if (authorityBinding is not null) message.Options.Set(ConsoleAuthorityRequestOptions.Expected, authorityBinding);
                    return message;
                },
                "POST /api/v1/admin/connections/{id}/layers",
                new(AdminFailureMappings.ServerMessageAndFieldErrors, PublishOutcome())),
            cancellationToken);
    }

    private static AdminResponseReader<HonuaAdminLayerPublishOutcome> PublishOutcome() =>
        async (contract, response, cancellationToken) =>
        {
            if (response.StatusCode != HttpStatusCode.Accepted)
            {
                var layer = await AdminResponseBodies.Envelope<HonuaAdminPublishedLayerSummary>(WriteEnvelope, MissingData)(
                    contract, response, cancellationToken).ConfigureAwait(false);
                return layer.Data is { } published
                    ? HonuaAdminEndpointResult<HonuaAdminLayerPublishOutcome>.FromData(new() { Layer = published })
                    : HonuaAdminEndpointResult<HonuaAdminLayerPublishOutcome>.FromIssue(layer.Issue!);
            }

            var queued = await AdminResponseBodies.Envelope<HonuaAdminLayerPublishQueued>(WriteEnvelope, MissingData)(
                contract, response, cancellationToken).ConfigureAwait(false);
            return queued.Data is { JobId.Length: > 0 } job
                ? HonuaAdminEndpointResult<HonuaAdminLayerPublishOutcome>.FromData(new() { Queued = job })
                : HonuaAdminEndpointResult<HonuaAdminLayerPublishOutcome>.FromIssue(queued.Issue
                    ?? new("Unsupported", contract, "The Honua server queued the publish without a job id.", (int)response.StatusCode));
        };
}
