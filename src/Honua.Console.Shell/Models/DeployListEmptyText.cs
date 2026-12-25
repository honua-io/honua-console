namespace Honua.Console.Shell.Models;

public sealed record DeployListEmptyText(string Title, string Message)
{
    public static DeployListEmptyText NoReleaseOperation { get; } = new(
        "No open release operation", "None of the operations of the releases on this page is open.");

    public static DeployListEmptyText NoPromotion { get; } = new(
        "No open promotion", "None of the operations of the releases, or opened by link or ID, is an open promotion.");

    public static DeployListEmptyText NoOpenedOperation { get; } = new(
        "No open operation among those looked up", "Only the operations opened by link or ID are looked up. None of them is open.");

    public static DeployListEmptyText NoReleaseOrOpenedOperation { get; } = new(
        "No open operation among those looked up",
        "Only the operations of the releases and the ones opened by link or ID are looked up. None of them is open.");

    public static DeployListEmptyText OfPage(DeployOperationListQuery query, DeployOperationListView page)
    {
        if (page.Page > 1 || page.TotalCount > 0)
        {
            return new("No operation on this page", "The server returned no operation for this page of the list.");
        }

        return string.IsNullOrWhiteSpace(query.Status) && string.IsNullOrWhiteSpace(query.Kind)
            ? new("No deploy operation", "The server returned no deploy operation.")
            : new("No matching operation", "The server returned no operation for the selected status and kind.");
    }
}
