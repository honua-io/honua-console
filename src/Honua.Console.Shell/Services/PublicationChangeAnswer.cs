using Honua.Console.Contracts;

namespace Honua.Console.Shell.Services;

internal static class PublicationChangeAnswer
{
    // A success that names no publication does not say what is live now.
    public static HonuaAdminEndpointIssue? FindIssue(this HonuaAdminEndpointResult<HonuaContentPublicationDetail> answer, string contract) =>
        answer.Issue ?? (answer.Data?.Route is { PublicationId.Length: > 0 }
            ? null
            : new(ConsoleWriteOutcome.UnverifiedState, contract, "The server did not name the publication.", 200));
}
