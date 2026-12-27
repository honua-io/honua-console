using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.IntegrationTests;

internal static class SceneTestCapabilities
{
    public static IConsoleCapabilityManifest Served() =>
        new ConsoleCapabilityManifest([ConsoleCapabilityKeys.SceneCatalog, ConsoleCapabilityKeys.ScenePointCloudIngest]);
}

internal class ForwardingSceneClient(IConsoleSceneClient inner) : IConsoleSceneClient
{
    public virtual Task<SceneReadResult<SceneListResponse>> ListScenesAsync(CancellationToken cancellationToken = default) =>
        inner.ListScenesAsync(cancellationToken);

    public virtual Task<SceneReadResult<IReadOnlyList<SceneDatasetSummary>>> ListDatasetsAsync(CancellationToken cancellationToken = default) =>
        inner.ListDatasetsAsync(cancellationToken);

    public virtual Task<SceneReadResult<PointCloudIngestResult>> IngestPointCloudAsync(
        PointCloudIngestRequest request,
        CancellationToken cancellationToken = default) =>
        inner.IngestPointCloudAsync(request, cancellationToken);

    public virtual Task<SceneReadResult<SceneArchiveIngestResult>> IngestArchiveAsync(
        SceneArchiveIngestRequest request,
        CancellationToken cancellationToken = default) =>
        inner.IngestArchiveAsync(request, cancellationToken);

    public virtual Task<SceneReadResult<SceneModelIngestResult>> IngestModelAsync(
        SceneModelIngestRequest request,
        CancellationToken cancellationToken = default) =>
        inner.IngestModelAsync(request, cancellationToken);

    public virtual Task<SceneReadResult<CityGmlIngestResult>> IngestCityGmlAsync(
        CityGmlIngestRequest request,
        CancellationToken cancellationToken = default) =>
        inner.IngestCityGmlAsync(request, cancellationToken);

    public virtual Task<SceneReadResult<GenerateSceneResult>> GenerateSceneAsync(
        GenerateSceneRequest request,
        CancellationToken cancellationToken = default) =>
        inner.GenerateSceneAsync(request, cancellationToken);

    public virtual Task<SceneReadResult<IReadOnlyList<SceneJobStatusResult>>> ListJobsAsync(CancellationToken cancellationToken = default) =>
        inner.ListJobsAsync(cancellationToken);

    public virtual Task<SceneReadResult<SceneJobStatusResult>> GetJobAsync(
        string jobId,
        CancellationToken cancellationToken = default) =>
        inner.GetJobAsync(jobId, cancellationToken);

    public virtual Task<SceneReadResult<bool>> CancelJobAsync(
        string jobId,
        CancellationToken cancellationToken = default) =>
        inner.CancelJobAsync(jobId, cancellationToken);

    public virtual Task<SceneReadResult<bool>> DeactivateSceneAsync(
        Guid datasetId,
        CancellationToken cancellationToken = default) =>
        inner.DeactivateSceneAsync(datasetId, cancellationToken);

    public virtual Task<string?> ResolveTilesetUrlAsync(
        string sceneId,
        CancellationToken cancellationToken = default) =>
        inner.ResolveTilesetUrlAsync(sceneId, cancellationToken);

    public virtual Task<string?> ResolveI3sUrlAsync(
        string sceneId,
        CancellationToken cancellationToken = default) =>
        inner.ResolveI3sUrlAsync(sceneId, cancellationToken);

    public virtual Task<string?> ResolveGeoVolumesUrlAsync(
        string sceneId,
        CancellationToken cancellationToken = default) =>
        inner.ResolveGeoVolumesUrlAsync(sceneId, cancellationToken);
}
