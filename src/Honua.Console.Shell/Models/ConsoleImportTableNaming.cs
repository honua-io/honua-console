namespace Honua.Console.Shell.Models;

// Mirrors how honua-server names an imported table, so the form can say where the rows will land.
public static class ConsoleImportTableNaming
{
    public const string DefaultSchema = "honua_data";
    private const string StoredPrefix = "imported_";
    private const int MaxStoredNameLength = 40;
    private const int ShortenedPrefixLength = 27;

    private const int MaxTableNameLength = 63;
    private const string FallbackTableName = "imported_table";

    private static readonly HashSet<string> ReservedWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "select", "insert", "update", "delete", "drop", "create", "alter", "table", "index", "view", "database", "schema"
    };

    // Suggests a name that passes the server's table-name rule: starts with a letter, at most 63 characters, not a reserved word.
    public static string FromFileName(string fileName)
    {
        var sanitized = Sanitize(Path.GetFileNameWithoutExtension(fileName).Trim().ToLowerInvariant()).Trim('_');
        if (sanitized.Length == 0) return FallbackTableName;
        var named = char.IsAsciiLetter(sanitized[0]) ? sanitized : "t_" + sanitized;
        if (ReservedWords.Contains(named)) named += "_data";
        return named.Length <= MaxTableNameLength ? named : named[..MaxTableNameLength].TrimEnd('_');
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
