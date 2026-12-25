using System.Globalization;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

// A publication that is not a report is unsupported, so the builder does not render another artifact kind.
public sealed class HonuaServerStudioReportPublicationDataSource : IStudioReportPublicationDataSource
{
    private const string Surface = "Report builder";
    private const string GetContract = "GET /api/v1/console/publications/{publicationId}";
    private const string PublishContract = "POST /api/v1/console/publications";
    private const string RepublishContract = "POST /api/v1/console/publications/{publicationId}/republish";
    private const string RollbackContract = "POST /api/v1/console/publications/{publicationId}/rollback";

    private readonly IHonuaContentPublicationClient _client;

    public HonuaServerStudioReportPublicationDataSource(IHonuaContentPublicationClient client)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
    }

    public async Task<StudioReportPublicationLoad> LoadAsync(
        string publicationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(publicationId);

        var (detail, unreadable) = await ReadReportAsync(publicationId, cancellationToken).ConfigureAwait(false);
        return detail is null
            ? new StudioReportPublicationLoad(null, [unreadable!])
            : new StudioReportPublicationLoad(StudioReportPublicationMapper.ToView(detail), []);
    }

    public async Task<StudioReportEditorLoad> OpenForEditingAsync(
        string publicationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(publicationId);

        var (detail, unreadable) = await ReadReportAsync(publicationId, cancellationToken).ConfigureAwait(false);
        if (detail is null)
        {
            return new StudioReportEditorLoad(null, null, [unreadable!]);
        }

        var publication = StudioReportPublicationMapper.ToView(detail);
        var editor = new StudioReportEditorState
        {
            Title = publication.ActiveTitle ?? string.Empty,
            StoredVersion = (detail.Versions ?? []).FirstOrDefault(version => version.VersionId == publication.ActiveVersionId)
        };
        var content = await _client
            .GetVersionDocumentAsync(publication.PublicationId, publication.ActiveVersionId, cancellationToken)
            .ConfigureAwait(false);
        editor.ContentIssue = ApplyContent(editor, content);
        editor.Adopt(publication);
        editor.ContentLoaded = editor.ContentIssue is null;
        return new StudioReportEditorLoad(editor, publication, []);
    }

    private static string? ApplyContent(StudioReportEditorState editor, HonuaAdminEndpointResult<HonuaContentPublicationVersionDocument> content)
    {
        if (content.Issue is { } issue)
        {
            return $"The saved report content could not be loaded. {issue.Detail}";
        }

        if (editor.StoredVersion is null)
        {
            return "The server did not list the active version of this report, so republishing could lose its stored details. Roll back to a listed version to edit it.";
        }

        return StudioReportDocument.TryApply(editor, content.Data!.ContentPayload)
            ? null
            : "The saved report content could not be loaded. It is empty or in a format this editor cannot read.";
    }

    private async Task<(HonuaContentPublicationDetail? Detail, StudioReportCapabilityState? Unreadable)> ReadReportAsync(
        string publicationId,
        CancellationToken cancellationToken)
    {
        var result = await _client.GetAsync(publicationId, cancellationToken).ConfigureAwait(false);
        if (result.Issue is { } issue)
        {
            return (null, ToCapabilityState(GetContract, issue));
        }

        // System.Text.Json replaces the initializer with null when the server sends an explicit null route.
        var kind = result.Data!.Route?.Kind ?? string.Empty;
        return string.Equals(kind, HonuaContentPublicationKinds.Report, StringComparison.Ordinal)
            ? (result.Data, null)
            : (null, new StudioReportCapabilityState(
                Surface,
                "Unsupported",
                GetContract,
                $"Publication '{publicationId}' is a '{kind}' artifact, not a report. Open it in the matching Studio editor."));
    }

    public async Task<StudioReportCommandResult> PublishAsync(
        StudioReportEditorState state,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(state);

        var readiness = StudioReportPublishEvaluator.Evaluate(state);
        if (!readiness.CanPublish)
        {
            return new StudioReportCommandResult(
                false,
                $"Resolve before publish: {string.Join(" ", readiness.UnmetRequirements)}");
        }

        var payload = StudioReportDocument.Serialize(state);
        // No publication id yet => first publish claims a new server-owned route. An existing publication
        // id => republish a new immutable version and advance the active pointer (version pinning keeps the
        // earlier versions immutable for rollback).
        if (!state.IsPublished)
        {
            var publishResult = await _client.PublishAsync(
                    new HonuaPublishContentRequest
                    {
                        Kind = HonuaContentPublicationKinds.Report,
                        RouteSlug = string.IsNullOrWhiteSpace(state.RouteSlug) ? null : state.RouteSlug,
                        Title = state.Title,
                        ContentPayload = payload,
                        Policy = BuildPolicy(state.Visibility, state.Embeddable)
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            return publishResult.FindIssue(PublishContract) is { LeavesChangeOpen: true } open
                ? Unconfirmed(open)
                : ToCommandResult(PublishContract, publishResult, "Published report");
        }

        return await RepublishAsync(state, payload, cancellationToken).ConfigureAwait(false);
    }

    public Task<PublishedReportSearch> FindPublishedAsync(ReportAddress address, CancellationToken cancellationToken = default) =>
        PublishedReportList.FindAsync(_client, address, cancellationToken);

    private async Task<StudioReportCommandResult> RepublishAsync(
        StudioReportEditorState state, string payload, CancellationToken cancellationToken)
    {
        var current = await _client.GetAsync(state.PublicationId!, cancellationToken).ConfigureAwait(false);
        if (current.Issue is { } readIssue)
        {
            return new StudioReportCommandResult(
                false,
                $"The current policy could not be read, so nothing was republished. {readIssue.Detail}",
                Issue: ToCapabilityState(GetContract, readIssue));
        }

        if (current.Data?.Route is not { } storedRoute)
        {
            return new StudioReportCommandResult(false, "The current policy could not be read, so nothing was republished.");
        }

        if (PolicyDiffers(state, storedRoute.Policy))
        {
            var changedElsewhere = state.StoredAccess is not null && !state.HasPendingAccessChange;
            var message = changedElsewhere
                ? "This publication's visibility or embedding changed since you opened it, so nothing was republished. Open it again to review the latest policy."
                : "Visibility or embedding changed. Apply those changes with Update policy before republishing.";
            return new StudioReportCommandResult(false, message);
        }

        var request = StartFromStoredVersion(state) with { Title = state.Title, ContentPayload = payload };
        var result = await _client.RepublishAsync(state.PublicationId!, request, cancellationToken).ConfigureAwait(false);
        return result.FindIssue(RepublishContract) is { } issue
            ? await RefusedOrUnconfirmedAsync(new(_client, state.PublicationId!, request.ExpectedEtag), issue, cancellationToken).ConfigureAwait(false)
            : ToCommandResult(RepublishContract, result, "Republished report");
    }

    // These four describe the document that was loaded, which the edited one replaces.
    private static HonuaRepublishContentRequest StartFromStoredVersion(StudioReportEditorState state) =>
        (state.StoredVersion is { } stored ? HonuaRepublishContentRequest.KeepingEverythingFrom(stored) : new()) with
        {
            ContentHash = null,
            ContentVersionId = null,
            JobId = null,
            OperationId = null,
            ExpectedEtag = NullIfBlank(state.ETag)
        };

    private static async Task<StudioReportCommandResult> RefusedOrUnconfirmedAsync(
        PublicationConflict conflict,
        HonuaAdminEndpointIssue issue,
        CancellationToken cancellationToken)
    {
        if (!issue.LeavesChangeOpen)
        {
            return await RefusedAsync(conflict, issue, cancellationToken).ConfigureAwait(false);
        }

        return Unconfirmed(issue);
    }

    private static StudioReportCommandResult Unconfirmed(HonuaAdminEndpointIssue issue)
    {
        var reason = UnconfirmedPublicationChange.ReasonFrom(issue);
        return new(false, reason) { UnconfirmedReason = reason };
    }

    private static async Task<StudioReportCommandResult> RefusedAsync(
        PublicationConflict conflict,
        HonuaAdminEndpointIssue issue,
        CancellationToken cancellationToken)
    {
        var (explained, changed) = await conflict.ExplainAsync(issue, cancellationToken).ConfigureAwait(false);
        return Failed(issue.Contract, explained) with
        {
            Changed = changed is null ? null : StudioReportPublicationMapper.ToView(changed)
        };
    }

    private static StudioReportCommandResult Failed(string contract, HonuaAdminEndpointIssue issue) => new(
        false,
        issue.Detail,
        Issue: ToCapabilityState(contract, issue),
        FieldErrors: issue.FieldErrors);

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    public async Task<StudioReportCommandResult> RollbackAsync(
        string publicationId,
        string targetVersionId,
        string expectedEtag,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(publicationId);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetVersionId);

        var result = await _client.RollbackAsync(
                publicationId,
                new HonuaRollbackContentRequest
                {
                    TargetVersionId = targetVersionId,
                    ExpectedEtag = NullIfBlank(expectedEtag)
                },
                cancellationToken)
            .ConfigureAwait(false);

        return result.FindIssue(RollbackContract) is { } issue
            ? await RefusedOrUnconfirmedAsync(new(_client, publicationId, expectedEtag), issue, cancellationToken).ConfigureAwait(false)
            : ToCommandResult(RollbackContract, result, $"Rolled back to {targetVersionId}");
    }

    public async Task<StudioReportCommandResult> UpdatePolicyAsync(
        string publicationId,
        string visibility,
        bool embeddable,
        string? expectedEtag = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(publicationId);

        var current = await _client.GetAsync(publicationId, cancellationToken).ConfigureAwait(false);
        if (current.Issue is { } readIssue)
        {
            return PolicyReadFailed(readIssue);
        }

        var update = StartFromStoredPolicy(current.Data!.Route, expectedEtag) with { Visibility = NormalizeVisibility(visibility) };
        var result = await _client.UpdatePolicyAsync(
                publicationId,
                update with { Embed = update.Embed! with { AllowEmbedding = embeddable } },
                cancellationToken)
            .ConfigureAwait(false);

        if (result.Issue is { } issue)
        {
            return await RefusedAsync(new(_client, publicationId, update.ExpectedEtag), issue, cancellationToken).ConfigureAwait(false);
        }

        // A policy update creates no version, and its token must come from this response: a later read could
        // return the token of someone else's change and hide the conflict from the next save.
        var publication = StudioReportPublicationMapper.ToView(
            current.Data with { Route = result.Data!.Route ?? current.Data.Route });
        return new StudioReportCommandResult(
            true,
            $"Updated visibility to {publication.Visibility} (embed {(publication.Embeddable ? "on" : "off")}). {publication.AnonymousSharingNotice}".TrimEnd(),
            publication);
    }

    private static StudioReportCommandResult PolicyReadFailed(HonuaAdminEndpointIssue issue) => new(
        false,
        $"The current policy could not be read, so nothing was changed. {issue.Detail}",
        Issue: ToCapabilityState(GetContract, issue));

    // The server replaces the whole embed policy, so an update has to carry the stored one.
    private static HonuaUpdatePublicationPolicyRequest StartFromStoredPolicy(HonuaContentPublicationRouteState stored, string? expectedEtag)
    {
        return new()
        {
            Embed = stored.Policy.Embed,
            ExpectedEtag = NullIfBlank(expectedEtag) ?? NullIfBlank(stored.Etag)
        };
    }

    private static HonuaContentPublicationPolicy BuildPolicy(string visibility, bool embeddable) =>
        new()
        {
            Visibility = NormalizeVisibility(visibility),
            Embed = new HonuaContentEmbedPolicy { AllowEmbedding = embeddable }
        };

    private static bool PolicyDiffers(StudioReportEditorState state, HonuaContentPublicationPolicy? stored) =>
        !string.Equals(
            NormalizeVisibility(state.Visibility),
            NormalizeVisibility(stored?.Visibility),
            StringComparison.Ordinal)
        || state.Embeddable != (stored?.Embed?.AllowEmbedding ?? false);

    private static string NormalizeVisibility(string? visibility) =>
        string.IsNullOrWhiteSpace(visibility)
            ? HonuaContentPublicationVisibilities.Private
            : visibility.Trim().ToLowerInvariant();

    private StudioReportCommandResult ToCommandResult(
        string contract,
        HonuaAdminEndpointResult<HonuaContentPublicationDetail> result,
        string successPrefix)
    {
        if (result.Issue is { } issue)
        {
            return Failed(contract, issue);
        }

        var detail = result.Data!;
        var route = detail.Route ?? new();
        if (!string.Equals(route.Kind, HonuaContentPublicationKinds.Report, StringComparison.Ordinal))
        {
            return new StudioReportCommandResult(
                false,
                $"Publication '{route.PublicationId}' is a '{route.Kind}' artifact, not a report.",
                Issue: new StudioReportCapabilityState(Surface, "Unsupported", contract, "Not a report artifact."));
        }

        var view = StudioReportPublicationMapper.ToView(detail);
        return new StudioReportCommandResult(
            true,
            $"{successPrefix} ({view.PublicationId} · r{view.ActiveRevision}).",
            view);
    }

    private static StudioReportCapabilityState ToCapabilityState(string contract, HonuaAdminEndpointIssue issue) =>
        new(
            Surface,
            issue.State,
            issue.Contract ?? contract,
            issue.StatusCode is null
                ? issue.Detail
                : $"{issue.Detail} HTTP {issue.StatusCode.Value.ToString(CultureInfo.InvariantCulture)}.");
}
