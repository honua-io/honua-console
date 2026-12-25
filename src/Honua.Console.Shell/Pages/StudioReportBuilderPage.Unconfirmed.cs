using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Pages;

public partial class StudioReportBuilderPage
{
    private UnconfirmedPublicationChange? _unconfirmed;

    private UnconfirmedReportPublish? _unconfirmedPublish;

    private bool MustReadFirst => _unconfirmed is { NeedsRead: true } || _unconfirmedPublish is { NeedsRead: true };

    private bool ActionsOff => _busy || MustReadFirst;

    // The server refuses to save the open edits, because they started from an earlier state of the publication.
    private bool EditsAreBehind =>
        _editor is { IsPublished: true } editor
        && _publication is { } live
        && !string.Equals(editor.ETag, live.Etag, StringComparison.Ordinal);

    private bool PublishOff => ActionsOff || EditsAreBehind || _validation.HasBlockingClientErrors
        || _editor is not { } editor || !StudioReportPublishEvaluator.Evaluate(editor).CanPublish;

    private Task PublishAsync()
    {
        if (PublishOff)
        {
            return Task.CompletedTask;
        }

        var editor = _editor!;
        return editor.IsPublished
            ? RunCommandAsync(() => ReportData.PublishAsync(editor), ReportCommand.SaveContent)
            : PublishFirstAsync(editor);
    }

    private Task PublishFirstAsync(StudioReportEditorState editor)
    {
        var address = new ReportAddress(editor.RouteSlug, editor.Title);
        return RunExclusiveAsync(
            async () =>
            {
                var result = await SendAsync(() => ReportData.PublishAsync(editor), editor.Title);
                var search = result.Unconfirmed ? await ReportData.FindPublishedAsync(address) : null;
                return (Result: result, Search: search);
            },
            answer =>
            {
                if (answer.Search is null)
                {
                    _unconfirmedPublish = answer.Result.Succeeded ? null : _unconfirmedPublish;
                    ApplyCommandResult(answer.Result, ReportCommand.SaveContent);
                    return;
                }

                _status = null;
                _unconfirmedPublish = new(address, answer.Result.UnconfirmedReason!, answer.Search);
                ApplyStates([]);
            });
    }

    private Task LookAgainAsync() => RunExclusiveAsync(
        () => ReportData.FindPublishedAsync(_unconfirmedPublish!.Address),
        search => _unconfirmedPublish = _unconfirmedPublish! with { Search = search });

    private Task OpenFoundAsync(string publicationId) => ConfirmDiscardAsync(() => LoadAsync(publicationId));

    // When the operator went on before the answer arrived, the page shows something else, so the answer is announced.
    private async Task<StudioReportCommandResult> SendAsync(Func<Task<StudioReportCommandResult>> command, string? title)
    {
        var generation = _viewGeneration;
        var result = await command();
        if (generation != _viewGeneration)
        {
            AnnounceLate(result, string.IsNullOrWhiteSpace(title) ? "the report" : $"the report '{title}'");
        }

        return result;
    }

    private void AnnounceLate(StudioReportCommandResult result, string report)
    {
        if (result.Succeeded)
        {
            Notifications.Success($"The change of {report} was made. {result.Message}");
        }
        else if (result.UnconfirmedReason is { } reason)
        {
            Notifications.Warning($"Not confirmed: the change of {report} may be live. {reason}");
        }
        else
        {
            Notifications.Error($"The change of {report}: {result.Message}");
        }
    }

    public void Dispose() => _viewGeneration++;

    private Task RunCommandAsync(Func<Task<StudioReportCommandResult>> command, ReportCommand kind)
    {
        if (ActionsOff || (kind != ReportCommand.Rollback && EditsAreBehind))
        {
            return Task.CompletedTask;
        }

        var before = _publication;
        return RunExclusiveAsync(
            async () =>
            {
                var result = await SendAsync(command, before?.ActiveTitle);
                var read = result.Unconfirmed ? await ReportData.LoadAsync(before!.PublicationId) : null;
                return (Result: result, Read: read);
            },
            answer =>
            {
                if (answer.Read is null)
                {
                    _unconfirmed = StillUnconfirmed(answer.Result, kind);
                    ApplyCommandResult(answer.Result, kind);
                    return;
                }

                _status = null;
                _unconfirmed = new(answer.Result.UnconfirmedReason!, before!.ActiveRevision);
                ApplyRead(answer.Read);
            });
    }

    // An earlier change can still arrive after a later one was refused, or after the access settings were saved.
    private UnconfirmedPublicationChange? StillUnconfirmed(StudioReportCommandResult later, ReportCommand kind)
    {
        if (later.Succeeded && kind != ReportCommand.SaveAccess)
        {
            return null;
        }

        return (later.Publication ?? later.Changed) is { } read && _unconfirmed is { } change
            ? change with { LiveRevision = read.ActiveRevision }
            : _unconfirmed;
    }

    private Task ReadAgainAsync() =>
        RunExclusiveAsync(() => ReportData.LoadAsync(_publication!.PublicationId), ApplyRead);

    private void ApplyRead(StudioReportPublicationLoad read)
    {
        _unconfirmed = _unconfirmed! with { LiveRevision = read.Publication?.ActiveRevision };
        _publication = read.Publication ?? _publication;
        ApplyStates(read.CapabilityStates);
    }
}
