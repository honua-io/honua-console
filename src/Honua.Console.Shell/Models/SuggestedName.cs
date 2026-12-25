namespace Honua.Console.Shell.Models;

public static class SuggestedName
{
    // A name that the operator typed stays. An empty name, or the suggestion for the earlier choice, follows the new choice.
    public static string Follow(string current, string? earlierSuggestion, string suggestion) =>
        string.IsNullOrWhiteSpace(current) || string.Equals(current, earlierSuggestion, StringComparison.Ordinal)
            ? suggestion
            : current;
}
