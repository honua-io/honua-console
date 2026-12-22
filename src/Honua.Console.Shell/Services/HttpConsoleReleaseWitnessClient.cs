using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using Honua.Console.Contracts;

namespace Honua.Console.Shell.Services;

// Expected ids only select and validate server records; every displayed value comes from the server.
public sealed partial class HttpConsoleReleaseWitnessClient : IConsoleReleaseWitnessClient
{
    private readonly HttpClient _http;
    private readonly IConsoleEnvironmentProfileStore _profiles;
    private readonly IConsoleAccountSessionStore _sessions;
    private readonly string? _adminApiKey;

    public HttpConsoleReleaseWitnessClient(
        HttpClient http,
        IConsoleEnvironmentProfileStore profiles,
        IConsoleAccountSessionStore sessions,
        string? adminApiKey = null)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _profiles = profiles ?? throw new ArgumentNullException(nameof(profiles));
        _sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
        _adminApiKey = adminApiKey;
    }

    public async Task<OperateSectionResult<ConsoleReleaseWitnessEvidence>> ObserveAsync(
        ConsoleReleaseWitnessRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!IsFamily(request.Family)
            || HasBlank(request.ItemId, request.VersionId, request.ContentHash, request.ProposalId))
        {
            return Denied("The release witness requires exact map/app/dashboard item, version, content, and proposal identifiers.");
        }

        var profile = await _profiles.GetActiveProfileAsync(cancellationToken).ConfigureAwait(false);
        if (profile is null)
        {
            return Denied("No active environment profile is selected. Connect the candidate environment first.");
        }

        try
        {
            var version = await GetAsync(
                profile,
                "api/v1/admin/version",
                ReleaseWitnessJsonContext.Default.ReleaseVersionEnvelope,
                cancellationToken).ConfigureAwait(false);
            if (!version.IsAllowed) return Denied(version.Message, version.Detail, version.Status);
            var sourceRevision = version.Value?.Data?.SourceRevision?.Trim();
            if (sourceRevision is null || !FullRevision().IsMatch(sourceRevision))
            {
                return Denied("The running server did not expose a full source revision.",
                    "GET /api/v1/admin/version data.sourceRevision must be a lowercase 40-character Git SHA.");
            }

            var expectedKind = PublicationKindForFamily(request.Family);
            ReleasePublicationDetail? matchedPublication = null;
            string? cursor = null;
            for (var page = 0; page < 1000 && matchedPublication is null; page++)
            {
                var path = "api/v1/console/publications?limit=100";
                if (!string.IsNullOrWhiteSpace(cursor))
                {
                    path += $"&cursor={Uri.EscapeDataString(cursor)}";
                }

                var publications = await GetAsync(
                    profile,
                    path,
                    ReleaseWitnessJsonContext.Default.ReleasePublicationsResponse,
                    cancellationToken).ConfigureAwait(false);
                if (!publications.IsAllowed) return Denied(publications.Message, publications.Detail, publications.Status);
                matchedPublication = publications.Value?.Items.SingleOrDefault(candidate =>
                    candidate.Route is not null
                    && string.Equals(candidate.Route.Kind, expectedKind, StringComparison.Ordinal)
                    && candidate.Versions.Any(versionRow =>
                        string.Equals(versionRow.SourceContentId, request.ItemId, StringComparison.Ordinal)));
                cursor = publications.Value?.NextCursor?.Trim();
                if (string.IsNullOrWhiteSpace(cursor)) break;
            }
            if (matchedPublication is null)
            {
                return Denied($"Published {request.Family} item {request.ItemId} was not found on the candidate.");
            }
            var publicationId = matchedPublication.Route?.PublicationId?.Trim();
            if (string.IsNullOrWhiteSpace(publicationId))
            {
                return Denied($"Published {request.Family} item {request.ItemId} has no active publication.");
            }
            var matchedActive = matchedPublication.Versions.SingleOrDefault(versionRow =>
                string.Equals(versionRow.VersionId, matchedPublication.Route!.ActiveVersionId, StringComparison.Ordinal));
            if (matchedActive is null
                || !string.Equals(matchedActive.SourceContentId, request.ItemId, StringComparison.Ordinal)
                || !string.Equals(matchedActive.ContentVersionId, request.VersionId, StringComparison.Ordinal))
            {
                return Denied($"Published {request.Family} item {request.ItemId} is not on the expected immutable version.");
            }

            var publication = await GetAsync(
                profile,
                $"api/v1/console/publications/{Uri.EscapeDataString(publicationId)}",
                ReleaseWitnessJsonContext.Default.ReleasePublicationDetail,
                cancellationToken).ConfigureAwait(false);
            if (!publication.IsAllowed) return Denied(publication.Message, publication.Detail, publication.Status);
            var route = publication.Value?.Route;
            if (route is null || !string.Equals(route.PublicationId, publicationId, StringComparison.Ordinal))
            {
                return Denied("The publication detail did not preserve its registry identity.");
            }
            var active = publication.Value!.Versions.SingleOrDefault(versionRow =>
                string.Equals(versionRow.VersionId, route.ActiveVersionId, StringComparison.Ordinal));
            if (active is null
                || !string.Equals(active.SourceContentId, request.ItemId, StringComparison.Ordinal)
                || !string.Equals(active.ContentVersionId, request.VersionId, StringComparison.Ordinal)
                || !string.Equals(active.ContentHash, request.ContentHash, StringComparison.Ordinal))
            {
                return Denied("The active publication version does not match the exact Studio item/version/content hash.");
            }

            var query = "api/v1/admin/observability/audit?resourceType=operation_proposal"
                + $"&resourceId={Uri.EscapeDataString(request.ProposalId)}&action=operation.applied&pageSize=25";
            var audit = await GetAsync(
                profile,
                query,
                OperateObservabilityJsonContext.Default.ObservabilityAuditPageResponse,
                cancellationToken).ConfigureAwait(false);
            if (!audit.IsAllowed) return Denied(audit.Message, audit.Detail, audit.Status);
            var auditRow = audit.Value?.Items.SingleOrDefault(row =>
                string.Equals(row.ResourceId, request.ProposalId, StringComparison.Ordinal)
                && string.Equals(row.Action, "operation.applied", StringComparison.Ordinal)
                && string.Equals(row.Outcome, "success", StringComparison.OrdinalIgnoreCase));
            if (auditRow is null)
            {
                return Denied($"The audit trail omits successful approval evidence for proposal {request.ProposalId}.");
            }
            var auditOperationId = ReadAuditOperationId(auditRow.Details);
            if (auditOperationId is null)
            {
                return Denied("The approval audit evidence omits executionOperationId.",
                    "items[].details must be structured JSON containing executionOperationId; the Console will not copy it from the proposal response.");
            }

            var integrity = await GetAsync(
                profile,
                "api/v1/admin/observability/audit/verify",
                ReleaseWitnessJsonContext.Default.ReleaseAuditIntegrity,
                cancellationToken).ConfigureAwait(false);
            if (!integrity.IsAllowed) return Denied(integrity.Message, integrity.Detail, integrity.Status);
            if (integrity.Value?.Verified is not true)
            {
                return Denied("The candidate audit chain did not verify.");
            }

            var routePath = route.RoutePath?.Trim();
            if (string.IsNullOrWhiteSpace(routePath))
            {
                return Denied("The active publication does not expose a public route.");
            }
            // An absolute route path would replace the server address; only a link on this server is offered.
            var normalizedBase = profile.ServerBaseUri.AbsoluteUri.EndsWith('/')
                ? profile.ServerBaseUri
                : new Uri(profile.ServerBaseUri.AbsoluteUri + "/", UriKind.Absolute);
            if (!Uri.TryCreate(normalizedBase, routePath.TrimStart('/'), out var publicUri)
                || !IsOnServer(publicUri, profile.ServerBaseUri))
            {
                return Denied("The active publication's public route is not on this server.");
            }
            var publicUrl = publicUri.AbsoluteUri;
            return OperateSectionResult<ConsoleReleaseWitnessEvidence>.Allowed(new(
                sourceRevision,
                request.Family,
                active.SourceContentId!,
                active.ContentVersionId!,
                active.ContentHash!,
                auditRow.ResourceId!,
                publicationId,
                publicUrl,
                Required(auditRow.CorrelationId, "audit correlationId"),
                auditOperationId,
                AuditVerified: true));
        }
        catch (InvalidOperationException ex)
        {
            return Denied("Candidate evidence was ambiguous rather than uniquely bound.", ex.Message);
        }
        catch (Exception ex) when (
            ex is HttpRequestException or JsonException or OperationCanceledException
            && !cancellationToken.IsCancellationRequested)
        {
            // Transport and body failures carry client-internal text (fetch errors, JSON reader positions);
            // keep it out of the page and offer the same reload guidance as the page-level catch.
            return Denied("The candidate release evidence could not be read. Reload to try again.");
        }
    }

    private async Task<OperateSectionResult<T>> GetAsync<T>(
        Models.ConsoleEnvironmentProfile profile,
        string path,
        System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> typeInfo,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, ConsoleServerHttp.BuildUri(profile.ServerBaseUri, path));
        await ConsoleServerHttp.AttachAuthenticationAsync(
            request, _sessions, profile, _adminApiKey, cancellationToken).ConfigureAwait(false);
        using var response = await _http.SendAsync(
            request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var problem = await ConsoleServerHttp.ReadProblemAsync(
                response, $"The release witness read returned HTTP {(int)response.StatusCode}.", cancellationToken)
                .ConfigureAwait(false);
            return OperateSectionResult<T>.Denied(MapStatus(response.StatusCode), problem.Message, problem.Detail);
        }
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        var value = await JsonSerializer.DeserializeAsync(stream, typeInfo, cancellationToken).ConfigureAwait(false);
        return value is null
            ? OperateSectionResult<T>.Denied(OperateSectionStatus.Unavailable, "The release witness read returned an empty response.")
            : OperateSectionResult<T>.Allowed(value);
    }

    private static string? ReadAuditOperationId(string? details)
    {
        if (string.IsNullOrWhiteSpace(details)) return null;
        try
        {
            using var document = JsonDocument.Parse(details);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("executionOperationId", out var value)
                && value.ValueKind == JsonValueKind.String
                ? value.GetString()?.Trim() is { Length: > 0 } operationId ? operationId : null
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool IsFamily(string value) => value is "map" or "app" or "dashboard";
    private static string PublicationKindForFamily(string family) => family switch
    {
        "app" => "generated-app",
        _ => family,
    };
    private static bool IsOnServer(Uri candidate, Uri server) =>
        string.Equals(candidate.Scheme, server.Scheme, StringComparison.OrdinalIgnoreCase)
        && string.Equals(candidate.Authority, server.Authority, StringComparison.OrdinalIgnoreCase);
    private static bool HasBlank(params string[] values) => values.Any(string.IsNullOrWhiteSpace);
    private static string Required(string? value, string label) =>
        !string.IsNullOrWhiteSpace(value) ? value.Trim() : throw new InvalidOperationException($"Missing {label}.");
    private static OperateSectionResult<ConsoleReleaseWitnessEvidence> Denied(
        string message,
        string? detail = null,
        OperateSectionStatus status = OperateSectionStatus.Unavailable) =>
        OperateSectionResult<ConsoleReleaseWitnessEvidence>.Denied(status, message, detail);
    private static OperateSectionStatus MapStatus(HttpStatusCode status) => status switch
    {
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => OperateSectionStatus.Forbidden,
        HttpStatusCode.NotFound => OperateSectionStatus.Missing,
        HttpStatusCode.NotImplemented => OperateSectionStatus.Unsupported,
        _ => OperateSectionStatus.Unavailable,
    };

    [System.Text.RegularExpressions.GeneratedRegex("^[0-9a-f]{40}$", System.Text.RegularExpressions.RegexOptions.CultureInvariant)]
    private static partial System.Text.RegularExpressions.Regex FullRevision();
}

public sealed record ReleaseVersionEnvelope { public ReleaseVersionData? Data { get; init; } }
public sealed record ReleaseVersionData { public string? SourceRevision { get; init; } }
public sealed record ReleasePublicationsResponse
{
    public IReadOnlyList<ReleasePublicationDetail> Items { get; init; } = [];
    public string? NextCursor { get; init; }
}
public sealed record ReleasePublicationDetail
{
    public ReleasePublicationRoute? Route { get; init; }
    public IReadOnlyList<ReleasePublicationVersion> Versions { get; init; } = [];
}
public sealed record ReleasePublicationRoute
{
    public string? PublicationId { get; init; }
    public string? Kind { get; init; }
    public string? ActiveVersionId { get; init; }
    public string? RoutePath { get; init; }
}
public sealed record ReleasePublicationVersion
{
    public string? VersionId { get; init; }
    public string? SourceContentId { get; init; }
    public string? ContentVersionId { get; init; }
    public string? ContentHash { get; init; }
}
public sealed record ReleaseAuditIntegrity { public bool Verified { get; init; } }

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ReleaseVersionEnvelope))]
[JsonSerializable(typeof(ReleasePublicationsResponse))]
[JsonSerializable(typeof(ReleasePublicationDetail))]
[JsonSerializable(typeof(ReleaseAuditIntegrity))]
internal partial class ReleaseWitnessJsonContext : JsonSerializerContext;
