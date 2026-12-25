using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

public interface IStudioFormPackageDataSource
{
    Task<StudioFormWorkspace> GetWorkspaceAsync(CancellationToken cancellationToken = default);

    Task<StudioFormEditorLoad> LoadAsync(string? formId, CancellationToken cancellationToken = default);

    Task<StudioFormEditorLoad> LoadVersionAsync(
        string formId,
        int version,
        CancellationToken cancellationToken = default);

    Task<StudioFormStoredDrafts> ReadDraftsAsync(string formId, CancellationToken cancellationToken = default) =>
        Task.FromResult(new StudioFormStoredDrafts([], null, new StudioFormCapabilityState(
            "Form builder", "Unsupported", "GET /api/v1/admin/forms/{formId}/versions", "This environment does not list form versions.")));

    Task<StudioFormCommandResult> SaveDraftAsync(
        StudioFormEditorState state,
        CancellationToken cancellationToken = default);

    // Validation runs against the saved draft version, so unsaved edits are refused.
    Task<StudioFormCommandResult> ValidateAsync(
        StudioFormEditorState state,
        CancellationToken cancellationToken = default);

    // Publish runs only after the pre-publish gate passes.
    Task<StudioFormCommandResult> PublishAsync(
        StudioFormEditorState state,
        CancellationToken cancellationToken = default);

    Task<StudioFormCommandResult> ReopenAsync(
        string formId,
        int version,
        CancellationToken cancellationToken = default);

    Task<StudioFormOfflinePolicyView> GetOfflinePolicyAsync(
        string formId,
        CancellationToken cancellationToken = default);
}
