using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Pages;

public partial class OperateScenesPage
{
    private static readonly TimeSpan JobPollInterval = TimeSpan.FromSeconds(3);

    private readonly Dictionary<string, Guid> _datasetIdBySlug = new(StringComparer.OrdinalIgnoreCase);
    private ConsoleConfirmDialog? _confirmDialog;
    private string? _actionNotice;
    private string? _actionError;

    private bool _jobsSupported;
    private bool _jobsLoaded;
    private bool _loadingJobs;
    private string? _jobsError;
    private string? _cancellingJobId;
    private List<SceneJobStatusResult> _jobs = [];
    private CancellationTokenSource? _jobsPollCts;

    private string? _viewerI3sUrl;
    private string? _viewerGeoVolumesUrl;

    private async Task LoadDatasetsAsync()
    {
        if (_disposed) return;
        var result = await Scenes.ListDatasetsAsync().ConfigureAwait(false);
        if (_disposed) return;
        if (!result.IsOk || result.Value is null)
        {
            _datasetIdBySlug.Clear();
            return;
        }

        _datasetIdBySlug.Clear();
        foreach (var dataset in result.Value)
        {
            if (dataset.DatasetId != Guid.Empty
                && !string.IsNullOrWhiteSpace(dataset.Id)
                && string.Equals(dataset.Status, "active", StringComparison.OrdinalIgnoreCase))
            {
                _datasetIdBySlug[dataset.Id] = dataset.DatasetId;
            }
        }
    }

    private void RequestDeactivate(string sceneId, Guid datasetId)
    {
        _actionNotice = null;
        _actionError = null;
        _confirmDialog?.Open(
            title: $"Deactivate scene {sceneId}?",
            body: "The scene will be marked inactive and removed from public discovery. Stored assets remain until reclaimed.",
            confirmLabel: "Deactivate",
            cancelLabel: "Cancel",
            onConfirm: () => DeactivateConfirmedAsync(sceneId, datasetId));
    }

    private async Task DeactivateConfirmedAsync(string sceneId, Guid datasetId)
    {
        var result = await Scenes.DeactivateSceneAsync(datasetId).ConfigureAwait(false);
        if (_disposed) return;
        if (result.IsOk)
        {
            _actionNotice = $"Scene {sceneId} was deactivated.";
            _actionError = null;
            await ReadScenesAsync().ConfigureAwait(false);
            await LoadDatasetsAsync().ConfigureAwait(false);
        }
        else
        {
            _actionNotice = null;
            _actionError = string.IsNullOrWhiteSpace(result.Message)
                ? ScenePresentation.FallbackMessage(result.Status)
                : result.Message;
        }
        StateHasChanged();
    }

    private async Task LoadJobsAsync()
    {
        if (_disposed || _loadingJobs) return;
        _loadingJobs = true;
        try
        {
            var result = await Scenes.ListJobsAsync().ConfigureAwait(false);
            if (_disposed) return;
            _jobsLoaded = true;
            if (result.Status == SceneReadStatus.Unsupported)
            {
                _jobsSupported = false;
                _jobs.Clear();
                _jobsError = null;
                StopJobPolling();
                return;
            }

            if (!result.IsOk || result.Value is null)
            {
                _jobsError = string.IsNullOrWhiteSpace(result.Message)
                    ? ScenePresentation.FallbackMessage(result.Status)
                    : result.Message;
                return;
            }

            _jobsSupported = true;
            _jobsError = null;
            _jobs = result.Value.ToList();
            UpdateJobPolling();
        }
        finally
        {
            _loadingJobs = false;
        }
    }

    private async Task CancelJobAsync(string jobId)
    {
        if (_disposed || string.IsNullOrWhiteSpace(jobId) || _cancellingJobId is not null) return;
        _cancellingJobId = jobId;
        _jobsError = null;
        try
        {
            var result = await Scenes.CancelJobAsync(jobId).ConfigureAwait(false);
            if (_disposed) return;
            if (result.IsOk)
            {
                await LoadJobsAsync().ConfigureAwait(false);
                return;
            }
            await HandleCancelJobFailureAsync(result).ConfigureAwait(false);
        }
        finally
        {
            _cancellingJobId = null;
        }
    }

    private async Task HandleCancelJobFailureAsync(SceneReadResult<bool> result)
    {
        if (result.Status == SceneReadStatus.Unsupported)
        {
            _jobsSupported = false;
            StopJobPolling();
            return;
        }

        var message = string.IsNullOrWhiteSpace(result.Message)
            ? ScenePresentation.FallbackMessage(result.Status)
            : result.Message;
        if (result.Status != SceneReadStatus.Missing)
        {
            _jobsError = message;
            return;
        }

        await LoadJobsAsync().ConfigureAwait(false);
        if (_jobsSupported && string.IsNullOrWhiteSpace(_jobsError))
        {
            _jobsError = message;
        }
    }

    private void UpdateJobPolling()
    {
        if (_disposed || !_jobsSupported || !_jobs.Any(job => job.IsActive))
        {
            StopJobPolling();
            return;
        }

        if (_jobsPollCts is not null) return;
        _jobsPollCts = new CancellationTokenSource();
        _ = PollJobsLoopAsync(_jobsPollCts.Token);
    }

    private async Task PollJobsLoopAsync(CancellationToken token)
    {
        try
        {
            using var timer = new PeriodicTimer(JobPollInterval);
            while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
            {
                await InvokeAsync(async () =>
                {
                    if (_disposed) return;
                    await LoadJobsAsync().ConfigureAwait(false);
                    if (!_jobs.Any(job => job.IsActive))
                    {
                        await ReadScenesAsync().ConfigureAwait(false);
                        await LoadDatasetsAsync().ConfigureAwait(false);
                    }
                    StateHasChanged();
                }).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Polling stopped because no active jobs remain or the page disposed.
        }
    }

    private void StopJobPolling()
    {
        var cts = _jobsPollCts;
        _jobsPollCts = null;
        if (cts is null) return;
        cts.Cancel();
        cts.Dispose();
    }

    private static string JobStatusCssClass(string status) => status.ToLowerInvariant() switch
    {
        "succeeded" or "completed" => "console-state-success",
        "failed" or "error" => "console-state-danger",
        "cancelled" or "canceled" => "console-state-neutral",
        "running" or "queued" => "console-state-warning",
        _ => "console-state-neutral"
    };
}
