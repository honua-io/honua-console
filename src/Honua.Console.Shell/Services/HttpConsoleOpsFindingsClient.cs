using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Honua.Console.Contracts;

namespace Honua.Console.Shell.Services;

// Findings responses are bare JSON, and a proposed action requires the operator bearer unless the profile is an explicit sessionless headless service.
public sealed partial class HttpConsoleOpsFindingsClient : IConsoleOpsFindingsClient, IConsoleAlertInboxClient
{
    private const string NoProfileMessage =
        "No active environment profile is selected. Connect an environment to load ops findings.";

    private const string IncompleteOperationsMessage =
        "The server did not report that it read all its workflow operations, so findings about them can be missing.";

    private readonly HttpClient _http;
    private readonly IConsoleEnvironmentProfileStore _profileStore;
    private readonly IConsoleAccountSessionStore _sessionStore;
    private readonly string? _adminApiKey;
    private readonly IConsoleOperatorBearerProvider _operatorBearerProvider;
    private readonly ConsoleServerCredentialMode _credentialMode;

    public HttpConsoleOpsFindingsClient(
        HttpClient http,
        IConsoleEnvironmentProfileStore profileStore,
        IConsoleAccountSessionStore sessionStore,
        string? adminApiKey = null,
        IConsoleOperatorBearerProvider? operatorBearerProvider = null,
        ConsoleServerCredentialMode credentialMode = ConsoleServerCredentialMode.Interactive)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _profileStore = profileStore ?? throw new ArgumentNullException(nameof(profileStore));
        _sessionStore = sessionStore ?? throw new ArgumentNullException(nameof(sessionStore));
        _adminApiKey = string.IsNullOrWhiteSpace(adminApiKey) ? null : adminApiKey;
        _operatorBearerProvider = operatorBearerProvider
            ?? new ConsoleOperatorBearerProvider(
                sessionStore,
                new UnavailableConsoleOperatorBearerExchange(),
                TimeProvider.System);
        _credentialMode = credentialMode;
    }

    public async Task<OperateSectionResult<OpsFindingsListResponse>> ListAsync(
        CancellationToken cancellationToken = default)
    {
        var profile = await _profileStore.GetActiveProfileAsync(cancellationToken).ConfigureAwait(false);
        if (profile is null)
        {
            return OperateSectionResult<OpsFindingsListResponse>.Denied(
                OperateSectionStatus.Unavailable,
                NoProfileMessage);
        }

        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            ConsoleServerHttp.BuildUri(profile.ServerBaseUri, OpsFindingsRoutes.List));
        await ConsoleServerHttp.AttachAuthenticationAsync(
            request,
            _sessionStore,
            profile,
            _adminApiKey,
            cancellationToken).ConfigureAwait(false);

        try
        {
            using var response = await _http
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                return OperateSectionResult<OpsFindingsListResponse>.Denied(
                    MapStatus(response.StatusCode),
                    $"The honua-server ops-findings API returned {(int)response.StatusCode} {response.ReasonPhrase}.");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            var value = await JsonSerializer.DeserializeAsync(
                stream,
                OpsFindingsJsonContext.Default.OpsFindingsListResponse,
                cancellationToken).ConfigureAwait(false);

            return value is null
                ? OperateSectionResult<OpsFindingsListResponse>.Denied(
                    OperateSectionStatus.Unavailable,
                    "The honua-server ops-findings API returned an empty response.")
                : BuildFindingsListResult(value);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or JsonException)
        {
            return OperateSectionResult<OpsFindingsListResponse>.Denied(
                OperateSectionStatus.Unavailable,
                "The honua-server ops-findings API is unreachable or returned an unreadable response.");
        }
    }

    private static OperateSectionResult<OpsFindingsListResponse> BuildFindingsListResult(OpsFindingsListResponse value)
    {
        var incomplete = value.IncompleteSourceIds;
        var otherIncomplete = incomplete
            .Where(id => !string.Equals(id, OpsFindingsListResponse.WorkflowOperationsSourceId, StringComparison.Ordinal))
            .ToArray();
        var partial = !value.AreWorkflowOperationsComplete || otherIncomplete.Length > 0;
        var message = !partial
            ? string.Empty
            : otherIncomplete.Length > 0
                ? $"The server could not completely read all monitored signals ({string.Join(", ", incomplete)}), so findings may be missing."
                : IncompleteOperationsMessage;
        return OperateSectionResult<OpsFindingsListResponse>.Allowed(value, partialResult: partial, message);
    }

    public Task<OperateSectionResult<OpsFindingProposeResponse>> ProposeAsync(
        string findingId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(findingId);
        return SendFindingMutationAsync(
            new FindingMutation<OpsFindingProposeResponse>(
                OpsFindingsRoutes.Propose(findingId),
                OpsFindingsJsonContext.Default.OpsFindingProposeResponse,
                "This finding's condition has cleared or it no longer has a recommended action. The list has been refreshed."),
            cancellationToken);
    }

    public Task<OperateSectionResult<OpsFindingAcknowledgeResponse>> AcknowledgeAsync(
        string findingId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(findingId);
        return SendFindingMutationAsync(
            new FindingMutation<OpsFindingAcknowledgeResponse>(
                OpsFindingsRoutes.Acknowledge(findingId),
                OpsFindingsJsonContext.Default.OpsFindingAcknowledgeResponse,
                "This finding is no longer open at Warning or Critical, so there is nothing to acknowledge. The list has been refreshed."),
            cancellationToken);
    }

    private sealed record FindingMutation<T>(string Route, JsonTypeInfo<T> ResponseType, string NotFoundMessage);

    private async Task<OperateSectionResult<T>> SendFindingMutationAsync<T>(
        FindingMutation<T> mutation,
        CancellationToken cancellationToken)
    {
        var profile = await _profileStore.GetActiveProfileAsync(cancellationToken).ConfigureAwait(false);
        if (profile is null)
        {
            return OperateSectionResult<T>.Denied(OperateSectionStatus.Unavailable, NoProfileMessage);
        }

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            ConsoleServerHttp.BuildUri(profile.ServerBaseUri, mutation.Route));
        var authentication = await ConsoleServerHttp.AttachMutationAuthenticationAsync(
            request,
            _operatorBearerProvider,
            profile,
            _adminApiKey,
            _credentialMode,
            cancellationToken).ConfigureAwait(false);
        if (!authentication.IsAuthenticated)
        {
            return OperateSectionResult<T>.Denied(OperateSectionStatus.Forbidden, authentication.Message);
        }

        try
        {
            using var response = await _http
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return OperateSectionResult<T>.Denied(OperateSectionStatus.Missing, mutation.NotFoundMessage);
            }

            if (!response.IsSuccessStatusCode)
            {
                var problem = await ConsoleServerHttp.ReadProblemAsync(
                    response,
                    $"The honua-server ops-findings API returned {(int)response.StatusCode} {response.ReasonPhrase}.",
                    cancellationToken).ConfigureAwait(false);
                return UnansweredRequest.Describe<T>(request, response.StatusCode, problem)
                    ?? OperateSectionResult<T>.Denied(MapStatus(response.StatusCode), problem.Message, problem.Detail);
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            var value = await JsonSerializer.DeserializeAsync(stream, mutation.ResponseType, cancellationToken)
                .ConfigureAwait(false);

            return value is null ? UnansweredRequest.Describe<T>(request) : OperateSectionResult<T>.Allowed(value);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or JsonException)
        {
            return UnansweredRequest.Describe<T>(request, ex);
        }
    }

    private static OperateSectionStatus MapStatus(HttpStatusCode code) => code switch
    {
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => OperateSectionStatus.Forbidden,
        HttpStatusCode.Conflict => OperateSectionStatus.Conflict,
        HttpStatusCode.NotFound => OperateSectionStatus.Missing,
        HttpStatusCode.NotImplemented => OperateSectionStatus.Unsupported,
        _ => OperateSectionStatus.Unavailable
    };
}
