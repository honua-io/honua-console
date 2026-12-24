using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Honua.Console.Shell.Models;

public sealed partial record ProposalParameters
{
    public const int PreviewLimit = 20_000;

    // Agent tool calls carry their arguments as JSON text in this member.
    internal const string ArgumentsMember = "arguments";

    private const int StringLimit = 500;

    public required string Received { get; init; }

    public required string Preview { get; init; }

    public required bool PreviewIsShortened { get; init; }

    public required ProposalAccessValues Access { get; init; }

    public static ProposalParameters? From(JsonElement? payload)
    {
        var received = payload switch
        {
            { ValueKind: JsonValueKind.String } text => text.GetString(),
            { ValueKind: JsonValueKind.Object or JsonValueKind.Array } json => json.GetRawText(),
            _ => null,
        };
        if (string.IsNullOrWhiteSpace(received))
        {
            return null;
        }

        var (layout, layoutIsShortened) = LayOutPreview(received);
        var preview = Shorten(layout, PreviewLimit);
        return new ProposalParameters
        {
            Received = received,
            Preview = ShowInvisible(preview),
            PreviewIsShortened = layoutIsShortened || layout.Length > PreviewLimit,
            Access = ProposalAccessReader.Read(received),
        };
    }

    // Every value in full. Text that cannot be laid out as JSON is returned as received.
    public string LayOutComplete()
    {
        try
        {
            using var document = JsonDocument.Parse(Received);
            return ShowInvisible(ProposalJsonLayout.Complete(document.RootElement));
        }
        catch (Exception exception) when (IsUnreadable(exception))
        {
            return ShowInvisible(Received);
        }
    }

    internal static string Shorten(string value) => Shorten(value, StringLimit);

    // Direction and zero-width characters can make text read differently from what it holds.
    internal static string ShowInvisible(string text) =>
        InvisiblePattern().Replace(text, match => string.Create(CultureInfo.InvariantCulture, $"\\u{(int)match.Value[0]:X4}"));

    // JSON can parse and still hold an escape, such as half a surrogate pair, that has no string value.
    internal static bool IsUnreadable(Exception exception) =>
        exception is JsonException or InvalidOperationException or ArgumentException;

    private static (string Text, bool IsShortened) LayOutPreview(string received)
    {
        try
        {
            using var document = JsonDocument.Parse(received);
            return ProposalJsonLayout.Preview(document.RootElement);
        }
        catch (Exception exception) when (IsUnreadable(exception))
        {
            return (Shorten(received), received.Length > StringLimit);
        }
    }

    private static string Shorten(string value, int limit)
    {
        if (value.Length <= limit)
        {
            return value;
        }

        var kept = char.IsHighSurrogate(value[limit - 1]) ? limit - 1 : limit;
        return string.Create(CultureInfo.InvariantCulture, $"{value.AsSpan(0, kept)}… ({value.Length - kept} more characters)");
    }

    [GeneratedRegex(@"\p{Cf}", RegexOptions.CultureInvariant)]
    private static partial Regex InvisiblePattern();
}
