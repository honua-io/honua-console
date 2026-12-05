namespace Honua.Console.Shell.Models;

public static class ServiceReadAccessWarning
{
    public static string? Describe(bool allowAnonymous, IReadOnlyCollection<string> readRoles, IReadOnlyCollection<string> existingRoles)
    {
        if (allowAnonymous || readRoles.Count == 0)
        {
            return null;
        }

        var existing = new HashSet<string>(existingRoles, StringComparer.OrdinalIgnoreCase);
        if (existing.Count > 0 && !readRoles.Any(existing.Contains))
        {
            return "None of these roles exists in Honua. Only administrators and users whose identity provider sends one of these roles will be able to read this service.";
        }

        var names = string.Join(", ", readRoles.OrderBy(role => role, StringComparer.OrdinalIgnoreCase));
        return $"Only administrators and users with {names} will be able to read this service. Other signed-in users lose access when you save.";
    }
}
