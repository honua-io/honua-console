namespace Honua.Console.Shell.Models;

// Mirrors how honua-server names an imported table, so the form can say where the rows will land.
public static class ConsoleImportTableNaming
{
    public const string DefaultSchema = "honua_data";
    private const string StoredPrefix = "imported_";
    private const int MaxStoredNameLength = 40;
    private const int ShortenedPrefixLength = 27;

    public static string FromFileName(string fileName)
    {
        var sanitized = Sanitize(Path.GetFileNameWithoutExtension(fileName).Trim().ToLowerInvariant());
        return sanitized.Trim('_').Length == 0 ? "imported_table" : sanitized;
    }

    public static string Describe(string tableName, string? schema)
    {
        var target = string.IsNullOrWhiteSpace(schema) ? DefaultSchema : schema.Trim();
        var stored = StoredPrefix + Sanitize(tableName.Trim()).ToLowerInvariant();
        return stored.Length <= MaxStoredNameLength
            ? $"Will be stored as {target}.{stored}"
            : $"Will be stored in {target} under a shortened name that starts with {stored[..ShortenedPrefixLength]}";
    }

    private static string Sanitize(string value) =>
        new(value.Select(ch => char.IsAsciiLetterOrDigit(ch) || ch == '_' ? ch : '_').ToArray());
}
