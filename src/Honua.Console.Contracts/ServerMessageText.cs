using System.Text.RegularExpressions;

namespace Honua.Console.Contracts;

// The server's own words, made fit to show: one line, bounded, without credentials the server may have repeated
// from the request. Pages render the result as text, so Razor encodes it.
internal static partial class ServerMessageText
{
    private const int MaxLength = 500;

    public static string Clean(string? message) =>
        Shorten(UnprintablePattern().Replace(OperateSecretRedactor.Redact(message ?? string.Empty), " ").Trim());

    public static string JoinCleaned(IEnumerable<string> messages) =>
        Shorten(string.Join(' ', messages.Where(message => message.Length > 0).Distinct(StringComparer.Ordinal).Select(AsSentence)));

    private static string AsSentence(string message) => message[^1] is '.' or '!' or '?' or '…' ? message : $"{message}.";

    private static string Shorten(string line) =>
        line.Length <= MaxLength ? line : $"{line[..(MaxLength - 1)].TrimEnd()}…";

    [GeneratedRegex(@"[\s\p{Cc}\p{Cf}]+", RegexOptions.CultureInvariant)]
    private static partial Regex UnprintablePattern();
}
