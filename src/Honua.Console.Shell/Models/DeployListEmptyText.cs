namespace Honua.Console.Shell.Models;

public sealed record DeployListEmptyText(string Title, string Message)
{
    public static DeployListEmptyText NoReleaseOperation { get; } = new(
        "No open release operation", "None of the operations of the releases on this page is open.");
}
