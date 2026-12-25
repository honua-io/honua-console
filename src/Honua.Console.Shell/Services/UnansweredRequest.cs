using System.Net;
using System.Net.Http;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

// A change that was sent but not answered may have been carried out, so it is reported neither as done nor as failed.
internal static class UnansweredRequest
{
    public const string Message = "The server gave no usable answer, so it is not known whether the request was carried out.";

    private const string UnclearMessage = "Console cannot tell from this answer whether the request was carried out.";

    private const string SessionChangedMessage =
        "The Console session changed before the answer arrived, so the answer was not used. Read it again.";

    private const string UnreadMessage =
        "The honua-server deploy-control API is unreachable or returned an unreadable response.";

    public static bool IsReportedBy(string message) =>
        string.Equals(message, Message, StringComparison.Ordinal) || message.EndsWith(UnclearMessage, StringComparison.Ordinal);

    public static bool IsChange(HttpMethod method) => method != HttpMethod.Get;

    // A server error without a reason does not say how far a change got. With a reason the server says what failed,
    // and the change may still have started by then.
    public static OperateSectionResult<T>? Describe<T>(HttpRequestMessage request, HttpStatusCode code, ConsoleServerHttp.ProblemResponse problem)
    {
        var mayHaveStarted = IsChange(request.Method)
            && code is >= HttpStatusCode.InternalServerError and not HttpStatusCode.NotImplemented;
        if (!problem.HasServerMessage)
        {
            return mayHaveStarted
                || code is HttpStatusCode.BadGateway or HttpStatusCode.GatewayTimeout or HttpStatusCode.RequestTimeout
                ? Describe<T>(request)
                : null;
        }

        return mayHaveStarted
            ? OperateSectionResult<T>.Denied(
                OperateSectionStatus.Unavailable, $"{ServerMessageText.AsSentence(problem.Message)} {UnclearMessage}", problem.Detail)
            : null;
    }

    public static OperateSectionResult<T> Describe<T>(HttpRequestMessage request) =>
        OperateSectionResult<T>.Denied(
            OperateSectionStatus.Unavailable,
            IsChange(request.Method) ? Message
                : ConsoleWriteOutcome.IsUnverified(request) ? SessionChangedMessage
                : UnreadMessage);

    public static OperateSectionResult<T> Describe<T>(HttpRequestMessage request, Exception failure) =>
        ConsoleWriteOutcome.IsNotSent(request)
            ? OperateSectionResult<T>.Denied(OperateSectionStatus.Unavailable, $"The request was not sent. {failure.Message}")
            : Describe<T>(request);
}
