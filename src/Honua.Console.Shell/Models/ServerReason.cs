namespace Honua.Console.Shell.Models;

internal static class ServerReason
{
    private const string SentenceEnds = ".!?";

    // The server may leave out the full stop, and another sentence can follow the reason.
    public static string AsSentence(string reason)
    {
        var text = reason.TrimEnd();
        return text.Length > 0 && SentenceEnds.Contains(text[^1]) ? text : $"{text}.";
    }
}
