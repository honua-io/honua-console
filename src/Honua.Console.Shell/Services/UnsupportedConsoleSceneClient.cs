using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

public sealed class UnsupportedConsoleSceneClient : IConsoleSceneClient
{
    public Task<SceneReadResult<SceneListResponse>> ListScenesAsync(
        CancellationToken cancellationToken = default) => Unavailable<SceneListResponse>();

    public Task<SceneReadResult<IReadOnlyList<SceneDatasetSummary>>> ListDatasetsAsync(
        CancellationToken cancellationToken = default) => Unavailable<IReadOnlyList<SceneDatasetSummary>>();

    public Task<SceneReadResult<PointCloudIngestResult>> IngestPointCloudAsync(
        PointCloudIngestRequest request,
        CancellationToken cancellationToken = default) => Unavailable<PointCloudIngestResult>();

    public Task<SceneReadResult<SceneArchiveIngestResult>> IngestArchiveAsync(
        SceneArchiveIngestRequest request,
        CancellationToken cancellationToken = default) => Unavailable<SceneArchiveIngestResult>();

    public Task<SceneReadResult<SceneModelIngestResult>> IngestModelAsync(
        SceneModelIngestRequest request,
        CancellationToken cancellationToken = default) => Unavailable<SceneModelIngestResult>();

    public Task<SceneReadResult<CityGmlIngestResult>> IngestCityGmlAsync(
        CityGmlIngestRequest request,
        CancellationToken cancellationToken = default) => Unavailable<CityGmlIngestResult>();

    public Task<SceneReadResult<GenerateSceneResult>> GenerateSceneAsync(
        GenerateSceneRequest request,
        CancellationToken cancellationToken = default) => Unavailable<GenerateSceneResult>();

    public Task<SceneReadResult<IReadOnlyList<SceneJobStatusResult>>> ListJobsAsync(
        CancellationToken cancellationToken = default) => Unavailable<IReadOnlyList<SceneJobStatusResult>>();

    public Task<SceneReadResult<SceneJobStatusResult>> GetJobAsync(
        string jobId,
        CancellationToken cancellationToken = default) => Unavailable<SceneJobStatusResult>();

    public Task<SceneReadResult<bool>> CancelJobAsync(
        string jobId,
        CancellationToken cancellationToken = default) => Unavailable<bool>();

    public Task<SceneReadResult<bool>> DeactivateSceneAsync(
        Guid datasetId,
        CancellationToken cancellationToken = default) => Unavailable<bool>();

    public Task<string?> ResolveTilesetUrlAsync(
        string sceneId,
        CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);

    public Task<string?> ResolveI3sUrlAsync(
        string sceneId,
        CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);

    public Task<string?> ResolveGeoVolumesUrlAsync(
        string sceneId,
        CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);

    private static Task<SceneReadResult<T>> Unavailable<T>() =>
        Task.FromResult(SceneReadResult<T>.Denied(
            SceneReadStatus.Unavailable, ScenePresentation.MissingBindingMessage));
}
