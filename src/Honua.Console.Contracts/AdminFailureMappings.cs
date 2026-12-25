using System.Net;
using System.Text.Json;

namespace Honua.Console.Contracts;

internal delegate Task<HonuaAdminEndpointIssue> AdminFailureMapping(
    string contract,
    HttpResponseMessage response,
    CancellationToken cancellationToken);

internal static class AdminFailureMappings
{
    private static readonly string[] FailureMessageProperties = ["message", "detail", "title"];

    public static readonly AdminFailureMapping StatusDetail = AdminEndpointIssueFactory.CreateIssueAsync;

    // Sign-in, permission and retry failures keep the Console's own text, which says what to do next.
    public static readonly AdminFailureMapping StatusDetailWithRefusalReason = async (contract, response, cancellationToken) =>
    {
        var payload = await AdminEndpointIssueFactory.ReadBodyAsync(response, cancellationToken).ConfigureAwait(false);
        var issue = AdminEndpointIssueFactory.CreateIssue(contract, response, payload);
        return response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Conflict or HttpStatusCode.PreconditionFailed or HttpStatusCode.ServiceUnavailable
            && !IsOnlyTheStatusPhrase(response.StatusCode, payload)
                ? WithServerMessage(issue, payload)
                : issue;
    };

    public static readonly AdminFailureMapping ServerMessage = async (contract, response, cancellationToken) =>
    {
        var payload = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        return WithServerMessage(AdminEndpointIssueFactory.CreateIssue(contract, response, payload), payload);
    };

    public static readonly AdminFailureMapping ServerMessageAndFieldErrors = async (contract, response, cancellationToken) =>
    {
        var payload = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        var issue = WithServerMessage(AdminEndpointIssueFactory.CreateIssue(contract, response, payload), payload);
        return issue with { FieldErrors = issue.FieldErrors.Where(error => error.Message.Length > 0).ToArray() };
    };

    // Import and layer publish results list the field errors on their own, so the text carries only the server's message when there is one.
    public static readonly AdminFailureMapping ServerMessageBesideFieldErrors = async (contract, response, cancellationToken) =>
    {
        var payload = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        var issue = AdminEndpointIssueFactory.CreateIssue(contract, response, payload);
        var summary = AdminEndpointIssueFactory.IsRefusedAsInvalid(response.StatusCode)
            ? AdminEndpointIssueFactory.CreateIssue(contract, response.StatusCode)
            : issue;
        return issue with { Detail = WithServerMessage(summary, payload).Detail };
    };

    // A status-specific issue. Only a request refused as invalid also shows the server's reason.
    public static AdminFailureMapping FromStatus(Func<string, HttpStatusCode, HonuaAdminEndpointIssue> createIssue) =>
        (contract, response, cancellationToken) => AdminEndpointIssueFactory.IsRefusedAsInvalid(response.StatusCode)
            ? FromStatusWithServerMessage(createIssue)(contract, response, cancellationToken)
            : Task.FromResult(createIssue(contract, response.StatusCode));

    // A status-specific issue whose detail is replaced by the server's own message when the body carries one.
    public static AdminFailureMapping FromStatusWithServerMessage(Func<string, HttpStatusCode, HonuaAdminEndpointIssue> createIssue) =>
        async (contract, response, cancellationToken) =>
        {
            var payload = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var fieldErrors = AdminEndpointIssueFactory.CreateIssue(contract, response, payload).FieldErrors;
            return WithServerMessage(createIssue(contract, response.StatusCode) with { FieldErrors = fieldErrors }, payload);
        };

    private static bool IsOnlyTheStatusPhrase(HttpStatusCode status, string? payload)
    {
        using var standard = new HttpResponseMessage(status);
        return string.Equals(ParseServerMessage(payload), standard.ReasonPhrase, StringComparison.OrdinalIgnoreCase);
    }

    public static AdminResponseReader<T> AsReader<T>(AdminFailureMapping mapFailure) =>
        async (contract, response, cancellationToken) => HonuaAdminEndpointResult<T>.FromIssue(
            await mapFailure(contract, response, cancellationToken).ConfigureAwait(false));

    // A request refused as invalid can carry its reasons only in the field errors, so those are part of the text.
    public static HonuaAdminEndpointIssue WithServerMessage(HonuaAdminEndpointIssue issue, string? payload)
    {
        var message = issue.StatusCode is { } status && AdminEndpointIssueFactory.IsRefusedAsInvalid((HttpStatusCode)status)
            ? AdminEndpointIssueFactory.ReadRefusalReason(payload, issue.FieldErrors)
            : ParseServerMessage(payload);
        return string.IsNullOrEmpty(message) ? issue : issue with { Detail = message, HasServerReason = true };
    }

    // A flat ApiResponse failure ({ success:false, message }) or an RFC 7807 ProblemDetails ({ detail, title }).
    public static string? ParseServerMessage(string? payload)
    {
        if (TryParseObject(payload) is not { } document)
        {
            return null;
        }

        using (document)
        {
            return FailureMessageProperties
                .Select(name => document.RootElement.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                    ? ServerMessageText.Clean(value.GetString())
                    : null)
                .FirstOrDefault(message => !string.IsNullOrEmpty(message));
        }
    }

    public static JsonDocument? TryParseObject(string? payload)
    {
        if (string.IsNullOrWhiteSpace(payload))
        {
            return null;
        }

        try
        {
            var document = JsonDocument.Parse(payload);
            if (document.RootElement.ValueKind == JsonValueKind.Object)
            {
                return document;
            }

            document.Dispose();
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
