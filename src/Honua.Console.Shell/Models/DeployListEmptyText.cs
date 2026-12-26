namespace Honua.Console.Shell.Models;

public sealed record DeployListEmptyText(string Title, string Message)
{
    public static DeployListEmptyText NoReleaseOperation { get; } = new(
        "No open release operations", "No release operations on this page are currently open.");

    public static DeployListEmptyText NoPromotion { get; } = new(
        "No open promotions", "No release or tracked operations are currently open promotions.");

    public static DeployListEmptyText NoOpenedOperation { get; } = new(
        "No tracked operations open", "Paste an operation ID above to inspect a run on an older server.");

    public static DeployListEmptyText NoReleaseOrOpenedOperation { get; } = new(
        "No tracked operations open",
        "Paste an operation ID above to inspect a run on an older server, or review release operations.");

    public static DeployListEmptyText OfPage(DeployOperationListQuery query, DeployOperationListView page)
    {
        if (page.Page > 1 || page.TotalCount > 0)
        {
            return new("No operations on this page", "The server returned no operations for this page.");
        }

        return string.IsNullOrWhiteSpace(query.Status) && string.IsNullOrWhiteSpace(query.Kind)
            ? new("No deploy operations yet", "Upgrades, rollbacks, migrations, and promotions appear here.")
            : new("No matching operations", "No operations match the selected status and kind.");
    }
}
