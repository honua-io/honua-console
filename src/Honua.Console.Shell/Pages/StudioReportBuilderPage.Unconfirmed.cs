using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Pages;

public partial class StudioReportBuilderPage
{
    private UnconfirmedPublicationChange? _unconfirmed;

    private bool MustReadFirst => _unconfirmed is { NeedsRead: true };

    private bool ActionsOff => _busy || MustReadFirst;

    // The server refuses to save the open edits, because they started from an earlier state of the publication.
    private bool EditsAreBehind =>
        _editor is { IsPublished: true } editor
        && _publication is { } live
        && !string.Equals(editor.ETag, live.Etag, StringComparison.Ordinal);

    private Task RunCommandAsync(Func<Task<StudioReportCommandResult>> command, ReportCommand kind)
    {
        var before = _publication;
        return RunExclusiveAsync(
            async () =>
            {
                var result = await command();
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
