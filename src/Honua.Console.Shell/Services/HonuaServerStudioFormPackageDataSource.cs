using System.Globalization;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

public sealed class HonuaServerStudioFormPackageDataSource : IStudioFormPackageDataSource
{
    private const string Surface = "Form builder";
    private const string ListContract = "GET /api/v1/admin/forms";
    private const string LoadContract = "GET /api/v1/admin/forms/{formId}";
    private const string LoadVersionContract = "GET /api/v1/admin/forms/{formId}/versions/{version}";
    private const string ListVersionsContract = "GET /api/v1/admin/forms/{formId}/versions";
    private const string SaveContract = "POST/PUT /api/v1/admin/forms";
    private const string ValidateContract = "POST /api/v1/admin/forms/{formId}/versions/{version}/validate";
    private const string PublishContract = "POST /api/v1/admin/forms/{formId}/versions/{version}/publish";
    private const string ReopenContract = "POST /api/v1/admin/forms/{formId}/versions/{version}/reopen";
    private const string OfflineContract = "GET /api/v1/forms/{formId}/offline-policy";

    private readonly IHonuaFormPackageClient _client;

    public HonuaServerStudioFormPackageDataSource(IHonuaFormPackageClient client)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
    }

    public async Task<StudioFormWorkspace> GetWorkspaceAsync(CancellationToken cancellationToken = default)
    {
        var result = await _client.ListPackagesAsync(cancellationToken).ConfigureAwait(false);
        if (result.Issue is { } issue)
        {
            return new StudioFormWorkspace([], [ToCapabilityState(ListContract, issue)]);
        }

        var packages = (result.Data ?? [])
            .Select(StudioFormPackageMapper.ToListItem)
            .OrderByDescending(item => item.UpdatedAt)
            .ThenBy(item => item.Title, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        return new StudioFormWorkspace(packages, []);
    }

    public async Task<StudioFormEditorLoad> LoadAsync(string? formId, CancellationToken cancellationToken = default)
    {
        // A brand-new form opens a blank Console-owned authoring scaffold, not server data. Existing
        // packages always load their current version from the live server.
        if (string.IsNullOrWhiteSpace(formId))
        {
            return new StudioFormEditorLoad(StudioFormPackageMapper.CreateTemplate(), []);
        }

        return ToEditorLoad(LoadContract, await _client.GetCurrentAsync(formId, cancellationToken).ConfigureAwait(false));
    }

    public async Task<StudioFormEditorLoad> LoadVersionAsync(
        string formId,
        int version,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(formId);

        return ToEditorLoad(LoadVersionContract, await _client.GetVersionAsync(formId, version, cancellationToken).ConfigureAwait(false));
    }

    public async Task<StudioFormStoredDrafts> ReadDraftsAsync(string formId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(formId);

        var versions = await _client.ListVersionsAsync(formId, cancellationToken).ConfigureAwait(false);
        if (versions.Issue is { } versionsIssue)
        {
            return new StudioFormStoredDrafts([], null, ToCapabilityState(ListVersionsContract, versionsIssue));
        }

        var forms = await _client.ListPackagesAsync(cancellationToken).ConfigureAwait(false);
        if (forms.Issue is { } formsIssue)
        {
            return new StudioFormStoredDrafts([], null, ToCapabilityState(ListContract, formsIssue));
        }

        return new StudioFormStoredDrafts(
            [.. (versions.Data ?? []).Where(version => version.Status == HonuaFormPackageStatus.Draft).Select(version => version.Version).Order()],
            (forms.Data ?? []).FirstOrDefault(form => form.FormId == formId)?.CurrentDraftVersion);
    }

    public async Task<StudioFormCommandResult> SaveDraftAsync(
        StudioFormEditorState state,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(state);

        if (state.IsPublished)
        {
            return Failure("This version is published. Reopen it as a draft before editing.");
        }

        if (state.UnansweredSave is { } sent
            && await FindUnansweredSaveIssueAsync(state, sent, cancellationToken).ConfigureAwait(false) is { } readIssue)
        {
            return readIssue;
        }

        var result = await SendDraftAsync(state, cancellationToken).ConfigureAwait(false);
        if (result.Issue is { } issue)
        {
            if (issue.IsRefusal)
            {
                state.UnansweredSave = null;
            }

            return Failure(issue.Detail, ToCapabilityState(SaveContract, issue));
        }

        var saved = StudioFormPackageMapper.ToEditorState(result.Data!);
        // Editing the draft invalidates any earlier server validation, but the operator's offline-policy
        // review is a session decision that should survive a save so the publish gate is not reset.
        saved.LastValidation = null;
        saved.OfflinePolicyReviewed = state.OfflinePolicyReviewed;

        return new StudioFormCommandResult(
            true,
            $"Saved draft version {saved.Version.ToString(CultureInfo.InvariantCulture)}. Validate before publishing.",
            saved);
    }

    public async Task<StudioFormCommandResult> ValidateAsync(
        StudioFormEditorState state,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(state);

        // Validation, like save and publish, applies only to the open draft. A published version is terminal
        // in the builder, so refuse rather than validating an immutable version (matches SaveDraftAsync).
        if (state.IsPublished)
        {
            return Failure("This version is published. Reopen it as a draft before validating.");
        }

        if (!state.IsExistingPackage)
        {
            return Failure("Save the draft before running server validation.");
        }

        // Validation runs against the saved server version, so validating with unsaved local edits would
        // report on stale content. Require a save first so the result reflects what publish will use.
        if (StudioFormPackageMapper.HasUnsavedEdits(state))
        {
            return Failure("Save your latest edits before validating; server validation runs against the saved draft.");
        }

        var result = await _client
            .ValidateAsync(state.FormId!, state.Version, cancellationToken)
            .ConfigureAwait(false);
        if (result.Issue is { } issue)
        {
            return Failure(issue.Detail, ToCapabilityState(ValidateContract, issue));
        }

        var validation = StudioFormPackageMapper.ToValidationView(result.Data);
        state.LastValidation = validation;

        var message = validation is { IsValid: true }
            ? "Server validation passed."
            : $"Server validation reported {validation?.Issues.Count ?? 0} issue(s).";

        return new StudioFormCommandResult(true, message, state, validation);
    }

    public async Task<StudioFormCommandResult> PublishAsync(
        StudioFormEditorState state,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(state);

        // A published version is terminal in the builder: publish applies only to the open draft, so refuse
        // here rather than sending a request the server rejects for an immutable version. The only forward
        // action is Reopen (matches the SaveDraftAsync guard). This also closes the path where editing the
        // offline-review flag (excluded from the dirty signature) on a published form re-satisfied the gate.
        if (state.IsPublished)
        {
            return Failure("This version is published. Reopen it as a draft before publishing a new version.");
        }

        // AC#2/AC#3: enforce the explicit offline-policy review and a configured + validated submit
        // target before the Console offers publish to the server.
        var readiness = StudioFormPublishEvaluator.Evaluate(state);
        if (!readiness.CanPublish)
        {
            return Failure(
                $"Resolve {readiness.UnmetRequirements.Count.ToString(CultureInfo.InvariantCulture)} requirement(s) before publish: "
                + string.Join(" ", readiness.UnmetRequirements));
        }

        if (await FindPublishConflictAsync(state, cancellationToken).ConfigureAwait(false) is { } conflict)
        {
            return conflict;
        }

        var result = await _client
            .PublishAsync(state.FormId!, state.Version, cancellationToken)
            .ConfigureAwait(false);
        if (result.Issue is { } issue)
        {
            if (StudioFormPackageMapper.ToValidationView(result.Data?.Validation) is { } validation)
            {
                state.LastValidation = validation;
                return new StudioFormCommandResult(
                    false,
                    $"Server publish validation reported {validation.Issues.Count.ToString(CultureInfo.InvariantCulture)} issue(s).",
                    state,
                    validation,
                    ToCapabilityState(PublishContract, issue));
            }

            return Failure(issue.Detail, ToCapabilityState(PublishContract, issue));
        }

        var published = StudioFormPackageMapper.ToEditorState(result.Data!);
        published.OfflinePolicyReviewed = true;
        return new StudioFormCommandResult(
            true,
            $"Published version {published.Version.ToString(CultureInfo.InvariantCulture)}.",
            published);
    }

    public async Task<StudioFormCommandResult> ReopenAsync(
        string formId,
        int version,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(formId);

        var result = await _client.ReopenAsync(formId, version, cancellationToken).ConfigureAwait(false);
        if (result.Issue is { } issue)
        {
            var state = ToCapabilityState(ReopenContract, issue);
            return issue.IsRefusal
                ? Failure(issue.Detail, state)
                : Failure($"{issue.Detail} The version may have been reopened all the same.", state);
        }

        var draft = StudioFormPackageMapper.ToEditorState(result.Data!);
        return new StudioFormCommandResult(
            true,
            $"Reopened version {version.ToString(CultureInfo.InvariantCulture)} as draft version {draft.Version.ToString(CultureInfo.InvariantCulture)}.",
            draft);
    }

    public async Task<StudioFormOfflinePolicyView> GetOfflinePolicyAsync(
        string formId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(formId);

        var result = await _client.GetOfflinePolicyAsync(formId, cancellationToken).ConfigureAwait(false);
        if (result.Issue is { } issue)
        {
            return new StudioFormOfflinePolicyView(false, [], ToCapabilityState(OfflineContract, issue));
        }

        var policy = result.Data!;
        return new StudioFormOfflinePolicyView(policy.Enabled, policy.AvailableTransports ?? []);
    }

    private Task<HonuaAdminEndpointResult<HonuaFormPackageVersion>> SendDraftAsync(StudioFormEditorState state, CancellationToken cancellationToken)
    {
        var document = StudioFormPackageMapper.ToDocument(state);
        if (!state.IsExistingPackage || string.IsNullOrWhiteSpace(state.ETag))
        {
            return _client.CreateDraftAsync(document, cancellationToken);
        }

        state.UnansweredSave = document;
        return _client.UpdateDraftAsync(state.FormId!, state.Version, state.ETag, document, cancellationToken);
    }

    // The server refuses an update that names an older revision, so a stored save without an answer would block
    // every later one. The draft goes on from that revision when it holds what this page sent.
    private async Task<StudioFormCommandResult?> FindUnansweredSaveIssueAsync(
        StudioFormEditorState state,
        HonuaFormPackageDocument sent,
        CancellationToken cancellationToken)
    {
        var stored = await _client.GetVersionAsync(state.FormId!, state.Version, cancellationToken).ConfigureAwait(false);
        if (stored.Issue is { } issue)
        {
            return Failure($"The draft could not be checked, so nothing was saved. {issue.Detail}", ToCapabilityState(LoadVersionContract, issue));
        }

        if (StoredContent.Matches(StudioFormPackageMapper.AsLoaded(stored.Data!.Package), StudioFormPackageMapper.AsLoaded(sent)))
        {
            state.ETag = stored.Data.ETag;
        }

        return null;
    }

    // The publish request names no revision, so the server publishes whatever the draft holds by then.
    private async Task<StudioFormCommandResult?> FindPublishConflictAsync(StudioFormEditorState state, CancellationToken cancellationToken)
    {
        var stored = await _client.GetVersionAsync(state.FormId!, state.Version, cancellationToken).ConfigureAwait(false);
        if (stored.Issue is { } readIssue)
        {
            return Failure($"The draft could not be checked, so nothing was published. {readIssue.Detail}", ToCapabilityState(LoadVersionContract, readIssue));
        }

        if (!string.Equals(stored.Data!.ETag, state.ETag, StringComparison.Ordinal)
            && !StoredContent.Matches(
                StudioFormPackageMapper.AsLoaded(stored.Data.Package),
                StudioFormPackageMapper.AsLoaded(StudioFormPackageMapper.ToDocument(state))))
        {
            return Failure("The stored draft differs from the one on this page, so nothing was published. Go back to the forms list and open the form again.");
        }

        return null;
    }

    private static StudioFormEditorLoad ToEditorLoad(string contract, HonuaAdminEndpointResult<HonuaFormPackageVersion> result) =>
        result.Issue is { } issue
            ? new StudioFormEditorLoad(null, [ToCapabilityState(contract, issue)])
            : new StudioFormEditorLoad(StudioFormPackageMapper.ToEditorState(result.Data!), []);

    private static StudioFormCommandResult Failure(string message, StudioFormCapabilityState? issue = null) =>
        new(false, message, Issue: issue);

    private static StudioFormCapabilityState ToCapabilityState(string contract, HonuaAdminEndpointIssue issue) =>
        new(
            Surface,
            issue.State,
            issue.Contract ?? contract,
            issue.StatusCode is null
                ? issue.Detail
                : $"{issue.Detail} HTTP {issue.StatusCode.Value.ToString(CultureInfo.InvariantCulture)}.");
}
