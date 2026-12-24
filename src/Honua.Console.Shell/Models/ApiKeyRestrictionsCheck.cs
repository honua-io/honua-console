using Honua.Console.Contracts;

namespace Honua.Console.Shell.Models;

public static class ApiKeyRestrictionsCheck
{
    // A save replaces the whole set, so it may only follow the set the editor opened with.
    public static HonuaAdminEndpointIssue? RefusalFor(
        AdminApiKeyResponse opened, HonuaAdminEndpointResult<AdminApiKeyResponse[]> current)
    {
        if (current is not { Issue: null, Data: { } keys })
        {
            return NotSaved($"The current restrictions of this key could not be read. {current.Issue?.Detail}".TrimEnd());
        }

        if (keys.FirstOrDefault(key => key.Id == opened.Id) is not { } stored)
        {
            return NotSaved("This key is no longer in the list.");
        }

        if (stored.UnknownMembers is { Count: > 0 } unknown)
        {
            return NotSaved($"This key has settings that Console does not know: {string.Join(", ", unknown.Keys)}. Saving here could remove a restriction.");
        }

        return IsSameSet(opened.AllowedReferrers, stored.AllowedReferrers) && IsSameSet(opened.AllowedIpRanges, stored.AllowedIpRanges)
            ? null
            : NotSaved($"The restrictions of this key changed after you opened this editor. They are now: referrer origins {Listed(stored.AllowedReferrers)}; IP ranges {Listed(stored.AllowedIpRanges)}. Close the editor, open it again and repeat your change.");
    }

    private static HonuaAdminEndpointIssue NotSaved(string reason) => new("Not saved", "API keys", $"{reason} Nothing was saved.");

    private static bool IsSameSet(IReadOnlyList<string>? left, IReadOnlyList<string>? right) =>
        new HashSet<string>(left ?? [], StringComparer.OrdinalIgnoreCase).SetEquals(right ?? []);

    private static string Listed(IReadOnlyList<string>? entries) => entries is { Count: > 0 } ? string.Join(", ", entries) : "any";
}
