using Honua.Console.Contracts;

namespace Honua.Console.Shell.Services;

// The server answers 409 for a changed publication and for other reasons, so the token is compared to tell them apart.
internal sealed record PublicationConflict(IHonuaContentPublicationClient Client, string PublicationId, string? SentEtag)
{
    public async Task<(HonuaAdminEndpointIssue Issue, HonuaContentPublicationDetail? Changed)> ExplainAsync(
        HonuaAdminEndpointIssue issue,
        CancellationToken cancellationToken)
    {
        if (issue.StatusCode != 409 || string.IsNullOrWhiteSpace(SentEtag))
        {
            return (issue, null);
        }

        var current = await Client.GetAsync(PublicationId, cancellationToken).ConfigureAwait(false);
        if (current.Data?.Route is not { Etag.Length: > 0 } route)
        {
            return (issue with { Detail = $"{issue.Detail} The Console could not check whether the publication changed since you opened it." }, null);
        }

        return string.Equals(route.Etag, SentEtag, StringComparison.Ordinal)
            ? (issue, null)
            : (issue with { Detail = $"This publication changed since you opened it, so nothing was changed. Open it again to continue from the latest version. {issue.Detail}" }, current.Data);
    }
}
