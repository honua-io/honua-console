using Honua.Console.Contracts;
using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

internal static class PublishedReportList
{
    // The server lists the oldest publication first, so the last match is the newest.
    public static async Task<PublishedReportSearch> FindAsync(
        IHonuaContentPublicationClient client, ReportAddress address, CancellationToken cancellationToken)
    {
        StudioReportPublicationView? found = null;
        string? cursor = null;
        do
        {
            var page = await client.ListAsync(cursor, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (page.Issue is { } issue)
            {
                return new(null, issue.Detail);
            }

            found = page.Data!.Items.Where(IsReport).Select(StudioReportPublicationMapper.ToView).LastOrDefault(address.Names) ?? found;
            cursor = page.Data.NextCursor;
        }
        while (!string.IsNullOrEmpty(cursor));

        return new(found);
    }

    private static bool IsReport(HonuaContentPublicationDetail publication) =>
        string.Equals(publication.Route?.Kind, HonuaContentPublicationKinds.Report, StringComparison.Ordinal);
}
