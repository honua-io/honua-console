namespace Honua.Console.Contracts;

internal delegate Task<HonuaAdminEndpointResult<T>> AdminResponseReader<T>(
    string contract,
    HttpResponseMessage response,
    CancellationToken cancellationToken);

internal sealed record AdminEndpointCall<T>(
    Func<HttpRequestMessage> CreateRequest,
    string Contract,
    AdminResponseHandling<T> Responses)
{
    public HttpCompletionOption Completion { get; init; } = HttpCompletionOption.ResponseContentRead;
}

internal sealed record AdminResponseHandling<T>(AdminResponseReader<T> ReadFailure, AdminResponseReader<T> ReadBody)
{
    public AdminResponseHandling(AdminFailureMapping mapFailure, AdminResponseReader<T> readBody)
        : this(AdminFailureMappings.AsReader<T>(mapFailure), readBody)
    {
    }
}

internal sealed class AdminEndpointTransport(HttpClient httpClient, string? apiKey, AdminTransportFailure transportFailure)
{
    private const string ApiKeyHeader = "X-API-Key";

    public async Task<HonuaAdminEndpointResult<T>> SendAsync<T>(AdminEndpointCall<T> call, CancellationToken cancellationToken)
    {
        using var request = call.CreateRequest();
        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            request.Headers.TryAddWithoutValidation(ApiKeyHeader, apiKey);
        }

        try
        {
            using var response = await httpClient.SendAsync(request, call.Completion, cancellationToken).ConfigureAwait(false);
            if (ConsoleWriteOutcome.IsUnverified(request))
                return HonuaAdminEndpointResult<T>.FromIssue(new(ConsoleWriteOutcome.UnverifiedState, call.Contract, ConsoleWriteOutcome.UnverifiedDetail));
            var read = response.IsSuccessStatusCode ? call.Responses.ReadBody : call.Responses.ReadFailure;
            var result = await read(call.Contract, response, cancellationToken).ConfigureAwait(false);
            return result with { ETag = response.Headers.TryGetValues("ETag", out var tags) ? tags.FirstOrDefault() : null };
        }
        catch (Exception ex) when (transportFailure.Matches(ex, cancellationToken))
        {
            var issue = transportFailure.CreateIssue(call.Contract, ex);
            return HonuaAdminEndpointResult<T>.FromIssue(ConsoleWriteOutcome.IsNotSent(request)
                ? issue with { NotSent = true, Detail = $"The request was not sent. {ex.Message}" }
                : issue);
        }
    }
}

internal sealed class AdminTransportFailure
{
    private readonly string _endpoint;
    private readonly Func<Exception, CancellationToken, bool> _matches;

    private AdminTransportFailure(string endpoint, Func<Exception, CancellationToken, bool> matches)
    {
        _endpoint = endpoint;
        _matches = matches;
    }

    // A TaskCanceledException without caller cancellation is an HttpClient timeout; caller cancellation
    // propagates so it cancels the calling operation instead of being masked as a transport failure.
    public static AdminTransportFailure Unreachable(string endpoint) =>
        new(endpoint, static (ex, cancellationToken) =>
            ex is HttpRequestException || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested));

    public static AdminTransportFailure UnreachableOrCancelled(string endpoint) =>
        new(endpoint, static (ex, _) => ex is HttpRequestException or TaskCanceledException);

    public bool Matches(Exception exception, CancellationToken cancellationToken) =>
        exception is IOException || _matches(exception, cancellationToken);

    // The client exception text (browser fetch errors, socket messages) is not operator guidance and can
    // leak client internals, so the detail stops at the operator sentence.
    // An HttpClient reports its own timeout as a cancellation caused by a TimeoutException.
    public HonuaAdminEndpointIssue CreateIssue(string contract, Exception exception) =>
        new("Unavailable", contract, exception.InnerException is TimeoutException
            ? $"{_endpoint} did not answer in time, so the Console stopped waiting. The server may still be working on the request."
            : $"{_endpoint} could not be reached. {RetryGuidance}");

    private const string RetryGuidance = "Check that the server is running and try again.";
}
