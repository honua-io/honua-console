using System.Globalization;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

// Turns the server's background publish job into what the publish pages show.
public static class ServiceLayerPublishProgress
{
    public const string QueuedState = "Queued";
    public const string PublishingState = "Publishing";
    public const string FailedState = "Publish failed";

    public static ServiceLayerPublishResult Queued(ServiceLayerPublishJob job, long rowsTotal) => new()
    {
        State = QueuedState,
        Detail = $"honua-server queued the publish of {Rows(rowsTotal)} as a background job. The layer is not live until the job finishes; keep this page open to follow it.",
        ServiceName = job.ServiceName,
        PendingJob = job
    };

    public static ServiceLayerPublishResult From(ServiceLayerPublishJob job, HonuaAdminEndpointResult<HonuaAdminLayerPublishJob> read) =>
        read switch
        {
            { Data: { } status } => FromStatus(job, status),
            { Issue.StatusCode: >= 400 and < 500 and not 408 and not 429 } => new()
            {
                State = ConsoleWriteOutcome.UnverifiedState,
                Detail = $"The Console can no longer read publish job {job.JobId}: {read.Issue.Detail}. The publish may still finish on honua-server. " +
                    $"Do not publish the table again: check the layers of service '{job.ServiceName}' first.",
                ServiceName = job.ServiceName
            },
            _ => new()
            {
                State = PublishingState,
                Detail = $"The publish job {job.JobId} is still being followed, but its status could not be read: {read.Issue?.Detail ?? "no status returned"}. Checking again shortly.",
                ServiceName = job.ServiceName,
                PendingJob = job
            }
        };

    private static ServiceLayerPublishResult FromStatus(ServiceLayerPublishJob job, HonuaAdminLayerPublishJob status) => status.Status switch
    {
        HonuaAdminLayerPublishJob.Completed => new()
        {
            Succeeded = true,
            State = "Published",
            Detail = $"The background job published {Rows(status.RowsMaterialized)}. The layer is live on honua-server and queryable through its FeatureServer endpoint.",
            LayerId = status.StorageLayerId,
            ServiceName = job.ServiceName,
            Enabled = true
        },
        HonuaAdminLayerPublishJob.Failed => new()
        {
            State = FailedState,
            Detail = $"The background publish job failed: {status.ErrorMessage ?? "the server gave no reason"}. The layer was not published.",
            ServiceName = job.ServiceName
        },
        HonuaAdminLayerPublishJob.Cancelled => new()
        {
            State = "Cancelled",
            Detail = "The background publish job was cancelled. The layer was not published.",
            ServiceName = job.ServiceName
        },
        _ => new()
        {
            State = status.Status == QueuedState ? QueuedState : PublishingState,
            Detail = $"Publishing in the background: {status.RowsMaterialized.ToString("N0", CultureInfo.InvariantCulture)} of {Rows(status.RowsTotal)} copied. The layer is not live until the job finishes.",
            ServiceName = job.ServiceName,
            PendingJob = job
        }
    };

    private static string Rows(long count) => $"{count.ToString("N0", CultureInfo.InvariantCulture)} rows";
}

// Follows a queued publish until the job finishes, reporting each status read.
public sealed class ServiceLayerPublishFollow(IServiceLayerPublishOperation operation, Func<ServiceLayerPublishResult, Task> onProgress)
{
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(2);

    // Leaving the page cancels the follow, not the job; the last status read is returned.
    public async Task<ServiceLayerPublishResult> RunAsync(ServiceLayerPublishResult started, CancellationToken cancellationToken)
    {
        var current = started;
        try
        {
            while (current.PendingJob is { } job)
            {
                await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(false);
                current = await operation.ReadPublishJobAsync(job, cancellationToken).ConfigureAwait(false);
                await onProgress(current).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }

        return current;
    }
}
