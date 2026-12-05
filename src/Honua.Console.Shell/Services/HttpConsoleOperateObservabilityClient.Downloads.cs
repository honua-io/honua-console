using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Security;

namespace Honua.Console.Shell.Services;

public sealed partial class HttpConsoleOperateObservabilityClient
{
    // The job's own artifact is the stored file id; only the operation status read returns a usable signed link.
    private static readonly string[] FileProducingJobKinds = ["Export", "TileExport", "TileCache"];

    private sealed record JobArtifacts(IReadOnlyList<OperateEvidenceLink> Items, OperateSectionStatus Status, string Message);

    // A download the server signed is shown even when the separate artifact list cannot be read.
    private async Task<JobArtifacts> ArtifactsWithDownloadAsync(
        ConsoleJobDetail detail, FetchResult<ConsoleJobArtifactPageResponse> artifactsFetch, CancellationToken cancellationToken)
    {
        IReadOnlyList<OperateEvidenceLink> listed = artifactsFetch.Ok
            ? OperateObservabilityMapper.MapJobArtifacts(artifactsFetch.Value!)
            : [];
        return await SignedDownloadAsync(detail, cancellationToken).ConfigureAwait(false) is { } download
            ? new([download, .. listed], OperateSectionStatus.Allowed, string.Empty)
            : new(listed, artifactsFetch.Status, artifactsFetch.Message);
    }

    private async Task<OperateEvidenceLink?> SignedDownloadAsync(ConsoleJobDetail detail, CancellationToken cancellationToken)
    {
        if (!FileProducingJobKinds.Contains(detail.Kind, StringComparer.OrdinalIgnoreCase)) return null;
        var fetch = await FetchAsync(
            ConsoleOperationDownload.Route(detail.JobId),
            ConsoleOperationDownloadJsonContext.Default.ConsoleOperationDownload,
            cancellationToken).ConfigureAwait(false);
        var href = fetch.Ok ? ConsoleSafeUrl.NormalizeHttpUrl(fetch.Value!.DownloadUrl) : null;
        return href is null
            ? null
            : new OperateEvidenceLink("download", "Download", href, "Signed download link from honua-server. Signed links expire.", detail.JobId);
    }
}
