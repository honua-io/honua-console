namespace Honua.Console.Shell.Services;

// The time limit of the HTTP client ends when the headers arrive, so a body that stalls needs a limit of its own.
internal static class TimeLimited
{
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(100);

    private const string UnreadMessage = "The server did not answer in time, or its answer could not be read.";

    public static Task<OperateSectionResult<T>> ReadAsync<T>(
        Func<CancellationToken, Task<OperateSectionResult<T>>> read, TimeSpan limit) => RunAsync(read, limit, UnreadMessage);

    // A change that breaks off or gets no answer in time may still have been carried out.
    public static Task<OperateSectionResult<T>> ChangeAsync<T>(
        Func<CancellationToken, Task<OperateSectionResult<T>>> change, TimeSpan limit) => RunAsync(change, limit, UnansweredRequest.Message);

    private static async Task<OperateSectionResult<T>> RunAsync<T>(
        Func<CancellationToken, Task<OperateSectionResult<T>>> request, TimeSpan limit, string withoutAnswer)
    {
        using var cancellation = new CancellationTokenSource(limit);
        try
        {
            return await request(cancellation.Token).WaitAsync(cancellation.Token);
        }
        catch (Exception)
        {
            return OperateSectionResult<T>.Denied(OperateSectionStatus.Unavailable, withoutAnswer);
        }
    }
}
