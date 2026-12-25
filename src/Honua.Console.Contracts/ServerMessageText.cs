using System.Text.RegularExpressions;

namespace Honua.Console.Contracts;

// The server's own words, made fit to show: one line, bounded, without credentials the server may have repeated
// from the request. Pages render the result as text, so Razor encodes it.
public static partial class ServerMessageText
{
    private const int MaxLength = 500;

    public static string Clean(string? message) =>
        Shorten(UnprintablePattern().Replace(OperateSecretRedactor.Redact(message ?? string.Empty), " ").Trim());

    public static string JoinCleaned(IEnumerable<string> messages) =>
        Shorten(string.Join(' ', messages.Where(message => message.Length > 0).Distinct(StringComparer.Ordinal).Select(AsSentence)));

    // The server may leave out the end mark, and another sentence can follow its text.
    public static string AsSentence(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var text = message.TrimEnd();
        return SentenceEndPattern().IsMatch(text) ? text : $"{text}.";
    }

    private static string Shorten(string line) =>
        line.Length <= MaxLength ? line : $"{line[..(MaxLength - 1)].TrimEnd()}…";

    // An end mark, which a closing quote or bracket can follow.
    [GeneratedRegex(@"[.!?…。؟।][\p{Pe}\p{Pf}\p{Pi}""']*\z", RegexOptions.CultureInvariant)]
    private static partial Regex SentenceEndPattern();

    [GeneratedRegex(@"[\s\p{Cc}\p{Cf}]+", RegexOptions.CultureInvariant)]
    private static partial Regex UnprintablePattern();
}
