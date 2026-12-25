using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Pages;

public partial class StudioReportBuilderPage
{
    private UnconfirmedPublicationChange? _unconfirmed;

    private bool ActionsOff => _busy || _unconfirmed is { NeedsRead: true };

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
                _unconfirmed = null;
                if (answer.Read is null)
                {
                    ApplyCommandResult(answer.Result, kind);
                    return;
                }

                _status = null;
                _unconfirmed = new(answer.Result.Message, before!.ActiveRevision);
                ApplyRead(answer.Read);
            });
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
