namespace Honua.Console.Shell.Services;

// Re-reads a background job until it stops being pending, reporting each read.
// Leaving the page cancels the follow, not the job; the last status read is returned.
public sealed class PendingJobFollow<T>(Func<T, CancellationToken, Task<T>> readNext, Func<T, bool> isPending, Func<T, Task> onProgress)
{
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(2);

    public async Task<T> RunAsync(T started, CancellationToken cancellationToken)
    {
        var current = started;
        try
        {
            while (isPending(current))
            {
                await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(false);
                current = await readNext(current, cancellationToken).ConfigureAwait(false);
                await onProgress(current).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }

        return current;
    }
}
