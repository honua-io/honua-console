using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

public interface IStudioReportPublicationDataSource
{
    Task<StudioReportPublicationLoad> LoadAsync(
        string publicationId,
        CancellationToken cancellationToken = default);

    Task<StudioReportEditorLoad> OpenForEditingAsync(
        string publicationId,
        CancellationToken cancellationToken = default);

    Task<StudioReportCommandResult> PublishAsync(
        StudioReportEditorState state,
        CancellationToken cancellationToken = default);

    Task<PublishedReportSearch> FindPublishedAsync(
        ReportAddress address,
        CancellationToken cancellationToken = default);

    // Rollback moves the active pointer to an existing non-active version and does not create a version.
    Task<StudioReportCommandResult> RollbackAsync(
        string publicationId,
        string targetVersionId,
        string expectedEtag,
        CancellationToken cancellationToken = default);

    // A policy update does not create a content version; the server records it as an audited event.
    Task<StudioReportCommandResult> UpdatePolicyAsync(
        string publicationId,
        string visibility,
        bool embeddable,
        string? expectedEtag = null,
        CancellationToken cancellationToken = default);
}
