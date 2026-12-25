namespace Honua.Console.Shell.Models;

public sealed record ReportAddress(string? RouteSlug, string Title)
{
    // Without an address of its own the server makes one from the title.
    public bool Names(StudioReportPublicationView report) => string.IsNullOrWhiteSpace(RouteSlug)
        ? string.Equals(report.ActiveTitle, Title, StringComparison.Ordinal)
        : string.Equals(report.RouteSlug, RouteSlug, StringComparison.Ordinal);
}

// Found is empty when the list has no such report. Unread says why the list is not known.
public sealed record PublishedReportSearch(StudioReportPublicationView? Found, string? Unread = null);

// A first publish that was sent without an answer that says whether the server made it.
public sealed record UnconfirmedReportPublish(ReportAddress Address, string Reason, PublishedReportSearch Search)
{
    public bool NeedsRead => Search.Unread is not null;

    public string Message => Search switch
    {
        { Unread: { } unread } =>
            $"Not confirmed: the report may be published. {Reason} The list of publications could not be read. {unread} Look again before you publish it another time.",
        { Found: { } found } =>
            $"Not confirmed. {Reason} The report '{found.ActiveTitle ?? found.RouteSlug}' is published at '{found.RouteSlug}'. Open it to see whether it is this one.",
        _ =>
            $"Not confirmed. {Reason} No such report was listed when this page last looked. It can still arrive, so look again before you publish it another time."
    };
}
