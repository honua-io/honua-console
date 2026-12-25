using System.Globalization;
using System.Net;

namespace Honua.Console.Contracts;

public static class AdminEndpointIssueFactory
{
    public static string MapState(HttpStatusCode statusCode) => statusCode switch
    {
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "Missing permission",
        HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed or HttpStatusCode.NotImplemented => "Unsupported",
        HttpStatusCode.Conflict or HttpStatusCode.PreconditionRequired or HttpStatusCode.PreconditionFailed => "Conflict",
        HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity => "Rejected",
        HttpStatusCode.TooManyRequests => "Throttled",
        _ => "Unavailable"
    };

    public static HonuaAdminEndpointIssue CreateIssue(string contract, HttpStatusCode statusCode)
    {
        var receipt = ConsoleFailureReceiptParser.FromStatus(statusCode);
        return CreateIssue(contract, statusCode, receipt);
    }

    public static HonuaAdminEndpointIssue CreateIssue(
        string contract,
        HttpResponseMessage response,
        string? body = null)
    {
        ArgumentNullException.ThrowIfNull(response);
        var receipt = ConsoleFailureReceiptParser.Parse(response, body);
        var issue = CreateIssue(contract, response.StatusCode, receipt);
        return IsRefusedAsInvalid(response.StatusCode) && ReadRefusalReason(body, issue.FieldErrors) is { Length: > 0 } reason
            ? issue with { Detail = reason }
            : issue;
    }

    internal static bool IsRefusedAsInvalid(HttpStatusCode statusCode) =>
        statusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity;

    internal static string ReadRefusalReason(string? body, IReadOnlyList<HonuaFieldValidationError> fieldErrors)
    {
        var summary = AdminFailureMappings.ParseServerMessage(body) ?? string.Empty;
        var fieldReasons = fieldErrors
            .Select(error => error.Message)
            .Where(message => !summary.Contains(message, StringComparison.Ordinal));
        return ServerMessageText.JoinCleaned(fieldReasons.Prepend(summary));
    }

    public static async Task<HonuaAdminEndpointIssue> CreateIssueAsync(
        string contract,
        HttpResponseMessage response,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(response);
        return CreateIssue(contract, response, await ReadBodyAsync(response, cancellationToken).ConfigureAwait(false));
    }

    internal static async Task<string?> ReadBodyAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or IOException)
        {
            // Headers and status remain a useful terminal receipt when a broken body stream cannot be read.
            return null;
        }
    }

    private static HonuaAdminEndpointIssue CreateIssue(
        string contract,
        HttpStatusCode statusCode,
        TerminalFailureReceipt receipt)
    {
        var detail = FormatDetail(statusCode, receipt);
        return new HonuaAdminEndpointIssue(MapState(statusCode), contract, detail, (int)statusCode)
        {
            Receipt = receipt,
            FieldErrors = receipt.FieldErrors.Select(error => new HonuaFieldValidationError
            {
                Code = error.Code ?? string.Empty,
                Severity = error.Severity,
                Path = error.Path,
                FieldId = error.FieldId,
                Message = ServerMessageText.Clean(error.Message)
            }).ToArray()
        };
    }

    private static string FormatDetail(HttpStatusCode statusCode, TerminalFailureReceipt receipt) => statusCode switch
    {
        HttpStatusCode.Unauthorized => "The Honua server rejected the request because admin authentication is missing.",
        HttpStatusCode.Forbidden => "The Honua server rejected the request because the current principal lacks admin permission.",
        HttpStatusCode.NotFound => "This server version does not offer this feature.",
        HttpStatusCode.MethodNotAllowed => "This server version does not support this action.",
        HttpStatusCode.NotImplemented => "This server does not offer this feature yet.",
        HttpStatusCode.Conflict or HttpStatusCode.PreconditionRequired or HttpStatusCode.PreconditionFailed =>
            "The Honua server reported a conflict for the admin request; reload before retrying.",
        HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity =>
            "The Honua server rejected the admin request; resolve the reported issues before retrying.",
        HttpStatusCode.TooManyRequests =>
            $"Too many requests (HTTP 429). {ConsoleFailureReceiptParser.FormatRetryWaitHint(receipt.RetryAfterSeconds)}",
        HttpStatusCode.ServiceUnavailable when !receipt.Retryable =>
            "The Honua server is unavailable (HTTP 503) and marked this failure as not retryable.",
        HttpStatusCode.ServiceUnavailable =>
            receipt.RetryAfterSeconds is > 0
                ? $"The Honua server is temporarily unavailable (HTTP 503). {ConsoleFailureReceiptParser.FormatRetryWaitHint(receipt.RetryAfterSeconds)}"
                : "The Honua server is temporarily unavailable (HTTP 503). Try again in a moment.",
        _ when receipt.Retryable =>
            receipt.RetryAfterSeconds is > 0
                ? $"The Honua server could not complete the request right now. {ConsoleFailureReceiptParser.FormatRetryWaitHint(receipt.RetryAfterSeconds)}"
                : "The Honua server could not complete the request right now. Try again in a moment.",
        _ => string.Format(
            CultureInfo.InvariantCulture,
            "The Honua server returned HTTP {0} ({1}).",
            (int)statusCode,
            statusCode)
    };
}
