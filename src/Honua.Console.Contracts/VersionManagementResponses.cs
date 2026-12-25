using System.Globalization;
using System.Net;
using System.Text.Json;

namespace Honua.Console.Contracts;

// A GeoServices endpoint can report a failure as an error object inside an HTTP 200.
internal static class VersionManagementResponses
{
    private const int TokenRefused = 498;
    private const int TokenRequired = 499;

    public static AdminResponseReader<T> UnlessError<T>(AdminResponseReader<T> readBody) =>
        async (contract, response, cancellationToken) =>
        {
            var payload = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return ReadErrorStatus(payload) is { } status
                ? HonuaAdminEndpointResult<T>.FromIssue(CreateIssue(contract, status, payload))
                : await readBody(contract, response, cancellationToken).ConfigureAwait(false);
        };

    public static async Task<HonuaAdminEndpointIssue> MapFailureAsync(
        string contract,
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var payload = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        return CreateIssue(contract, response.StatusCode, payload);
    }

    private static HonuaAdminEndpointIssue CreateIssue(string contract, HttpStatusCode statusCode, string? payload)
    {
        var state = statusCode switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or (HttpStatusCode)TokenRefused or (HttpStatusCode)TokenRequired => "Missing permission",
            HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed or HttpStatusCode.NotImplemented => "Unsupported",
            HttpStatusCode.BadRequest or HttpStatusCode.Conflict => "Rejected",
            _ => "Unavailable"
        };
        return new HonuaAdminEndpointIssue(state, contract, ParseFailureMessage(payload) ?? DescribeStatus(statusCode), (int)statusCode);
    }

    private static string DescribeStatus(HttpStatusCode statusCode) => statusCode switch
    {
        HttpStatusCode.Unauthorized => "The Honua server rejected the request because admin authentication is missing.",
        HttpStatusCode.Forbidden => "The current principal lacks permission to manage branch versions.",
        HttpStatusCode.NotFound => "The Honua server does not expose the VersionManagementServer for this service.",
        HttpStatusCode.NotImplemented => "Branch versioning is not supported by the configured data provider.",
        _ => string.Format(CultureInfo.InvariantCulture, "The Honua server returned HTTP {0} ({1}).", (int)statusCode, statusCode)
    };

    // A GeoServices error body ({ error: { message } }) takes precedence over the ApiResponse/ProblemDetails text.
    private static string? ParseFailureMessage(string? payload)
    {
        var message = ReadError(payload, error => error.TryGetProperty("message", out var text) && text.ValueKind == JsonValueKind.String
            ? ServerMessageText.Clean(text.GetString())
            : null) is { Length: > 0 } reported
                ? reported
                : AdminFailureMappings.ParseServerMessage(payload);
        return string.IsNullOrWhiteSpace(message) ? null : message;
    }

    private static HttpStatusCode? ReadErrorStatus(string? payload) => ReadError<HttpStatusCode?>(payload, error =>
        error.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.Number && code.TryGetInt32(out var status) && status >= 400
            ? (HttpStatusCode)status
            : HttpStatusCode.InternalServerError);

    private static T? ReadError<T>(string? payload, Func<JsonElement, T?> read)
    {
        using var document = AdminFailureMappings.TryParseObject(payload);
        return document is not null
            && document.RootElement.TryGetProperty("error", out var error)
            && error.ValueKind == JsonValueKind.Object
                ? read(error)
                : default;
    }
}
