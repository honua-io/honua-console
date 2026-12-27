using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

public interface IConsoleSceneClient
{
    Task<SceneReadResult<SceneListResponse>> ListScenesAsync(
        CancellationToken cancellationToken = default);

    Task<SceneReadResult<IReadOnlyList<SceneDatasetSummary>>> ListDatasetsAsync(
        CancellationToken cancellationToken = default);

    Task<SceneReadResult<PointCloudIngestResult>> IngestPointCloudAsync(
        PointCloudIngestRequest request,
        CancellationToken cancellationToken = default);

    Task<SceneReadResult<SceneArchiveIngestResult>> IngestArchiveAsync(
        SceneArchiveIngestRequest request,
        CancellationToken cancellationToken = default);

    Task<SceneReadResult<SceneModelIngestResult>> IngestModelAsync(
        SceneModelIngestRequest request,
        CancellationToken cancellationToken = default);

    Task<SceneReadResult<CityGmlIngestResult>> IngestCityGmlAsync(
        CityGmlIngestRequest request,
        CancellationToken cancellationToken = default);

    Task<SceneReadResult<GenerateSceneResult>> GenerateSceneAsync(
        GenerateSceneRequest request,
        CancellationToken cancellationToken = default);

    Task<SceneReadResult<IReadOnlyList<SceneJobStatusResult>>> ListJobsAsync(
        CancellationToken cancellationToken = default);

    Task<SceneReadResult<SceneJobStatusResult>> GetJobAsync(
        string jobId,
        CancellationToken cancellationToken = default);

    Task<SceneReadResult<bool>> CancelJobAsync(
        string jobId,
        CancellationToken cancellationToken = default);

    Task<SceneReadResult<bool>> DeactivateSceneAsync(
        Guid datasetId,
        CancellationToken cancellationToken = default);

    Task<string?> ResolveTilesetUrlAsync(
        string sceneId,
        CancellationToken cancellationToken = default);

    Task<string?> ResolveI3sUrlAsync(
        string sceneId,
        CancellationToken cancellationToken = default);

    Task<string?> ResolveGeoVolumesUrlAsync(
        string sceneId,
        CancellationToken cancellationToken = default);
}
