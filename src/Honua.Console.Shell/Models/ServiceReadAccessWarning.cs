namespace Honua.Console.Shell.Models;

public static class ServiceReadAccessWarning
{
    public static string? Describe(IReadOnlyCollection<string> readRoles, IReadOnlyCollection<string> existingRoles)
    {
        if (readRoles.Count == 0)
        {
            return null;
        }

        var names = $"Read roles: {string.Join(", ", readRoles.OrderBy(role => role, StringComparer.OrdinalIgnoreCase))}.";
        var existing = new HashSet<string>(existingRoles, StringComparer.OrdinalIgnoreCase);
        return existing.Count > 0 && !readRoles.Any(existing.Contains)
            ? $"{names} None of these roles exists in Honua. Check that your identity provider sends one of them."
            : names;
    }
}
