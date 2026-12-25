namespace Honua.Console.Contracts;

public static class ConsoleWriteOutcome
{
    public const string UnverifiedState = "Outcome unverified";
    public const string UnverifiedDetail = "The response was not confirmed. Read the original environment to check the outcome before making another change.";
    public static readonly HttpRequestOptionsKey<bool> Unverified = new("Honua.Console.Authority.OutcomeUnverified");
    public static bool IsUnverified(HttpRequestMessage request) => request.Options.TryGetValue(Unverified, out var unverified) && unverified;

    // Set by the transport on a request that it refused itself, so that no server received it.
    public static readonly HttpRequestOptionsKey<bool> NotSent = new("Honua.Console.Authority.NotSent");
    public static bool IsNotSent(HttpRequestMessage request) => request.Options.TryGetValue(NotSent, out var notSent) && notSent;
    public static string NotSentDetail(Exception reason) => $"The request was not sent. {reason.Message}";
}
