using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;

namespace Honua.Console.Shell.Pages;

// A save that the stored workflow stands in the way of, and the operator's choice to replace it.
public partial class StudioWorkflowEditorPage
{
    private ConsoleConfirmDialog? _replaceStoredDialog;
    private StudioWorkflowSaveConflict? _saveConflict;

    private bool HasSaveIssue(string command, StudioWorkflowSaveResult save)
    {
        _saveConflict = save.Conflict;
        return HasOperationIssue(command, save.BindingState?.Detail ?? save.Conflict?.Detail);
    }

    private void ClearOperationIssue()
    {
        _operationIssue = null;
        _saveConflict = null;
    }

    private void AskToReplaceStored()
    {
        if (_saveConflict is { } conflict)
        {
            _replaceStoredDialog!.Open(
                "Replace the stored workflow?",
                EventCallback.Factory.Create(this, () => ReplaceStoredAsync(conflict)).InvokeAsync,
                $"This overwrites the stored workflow \"{conflict.StoredTitle}\", last saved {ConsoleTimestampFormatter.FormatDateTime(conflict.StoredAt)}, with the workflow on this page.",
                "Replace stored workflow",
                "Keep stored workflow");
        }
    }

    // Accepting the stored time covers only the workflow the question named; a later change is refused again.
    private Task ReplaceStoredAsync(StudioWorkflowSaveConflict conflict)
    {
        _draft!.UpdatedAt = conflict.StoredAt;
        return SaveAsync();
    }
}
