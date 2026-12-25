using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

namespace Honua.Console.Shell.Pages;

// XLSForm import and export, and reopening: the commands that move between a form's versions.
public partial class StudioFormBuilderPage
{
    // Kept from an import or reopen without an answer until one is confirmed: each form's current draft before the first try.
    private readonly Dictionary<string, int> _draftsBeforeUnansweredTry = new(StringComparer.Ordinal);
    private (string Message, bool Failed)? _importNotice;

    private bool IsImporting => _importVisit is not null;

    private void ToggleImport() => _importOpen = !_importOpen && !IsImporting;

    private async Task OpenImportedForm(StudioFormXlsFormOutcome outcome)
    {
        if (_editor is null)
        {
            await LoadWorkspaceAsync();
        }

        if (_draftsBeforeUnansweredTry.Remove(outcome.FormId!, out var firstReplaced) && !ReplacedTheOpenDraft(outcome))
        {
            outcome = outcome with { ReplacedDraftVersion = firstReplaced };
        }

        if (_viewGeneration == _importVisit && await OpenForm(outcome.FormId!))
        {
            _status = _editor is null ? $"{outcome.Message}{DescribeReplacedDraft(outcome)}" : outcome.Message;
            _statusFailed = false;
            _replacedDraftVersion = outcome.ReplacedDraftVersion;
            return;
        }

        if (_editor is { IsPublished: false } open && open.FormId == outcome.FormId && open.Version != outcome.DraftVersion)
        {
            _currentDraftVersion = outcome.DraftVersion;
        }

        _importNotice = ($"{outcome.Message} Open it from the forms list.{DescribeReplacedDraft(outcome)}", false);
        ShowImportNotice();
    }

    private void KeepDraftsBeforeImport(StudioFormXlsFormOutcome outcome)
    {
        foreach (var (formId, draft) in outcome.DraftsBeforeUnansweredImport)
        {
            _draftsBeforeUnansweredTry.TryAdd(formId, draft);
        }

        if (_viewGeneration != _importVisit)
        {
            _importNotice = ($"The XLSForm import failed. {outcome.Message}", true);
            ShowImportNotice();
        }
    }

    private int? DraftBeforeUnansweredTry(StudioFormEditorState? opened) =>
        opened is { IsPublished: false, FormId: { } formId }
            && _draftsBeforeUnansweredTry.TryGetValue(formId, out var draft)
            && draft != opened.Version
                ? draft
                : null;

    private bool ReplacedTheOpenDraft(StudioFormXlsFormOutcome outcome) =>
        _editor is not null && _editor.FormId == outcome.FormId && _editor.Version == outcome.ReplacedDraftVersion;

    private string? DescribeReplacedDraft(StudioFormXlsFormOutcome outcome)
    {
        if (outcome.ReplacedDraftVersion is not { } replaced)
        {
            return null;
        }

        return ReplacedTheOpenDraft(outcome)
            ? $" The draft you have open, version {replaced}, is no longer the current draft of this form. Save it to make it the current draft again."
            : $" Draft version {replaced} is no longer the current draft of that form. It is still stored on the server.";
    }

    private Task Save() => RunCommandAsync(async () =>
    {
        var currentDraft = _currentDraftVersion;
        var result = await FormData.SaveDraftAsync(_editor!);
        if (!result.Succeeded)
        {
            return result;
        }

        if (result.State?.FormId is { } formId)
        {
            _draftsBeforeUnansweredTry.Remove(formId);
        }

        return result with { ReplacedDraftVersion = currentDraft };
    });

    // Opening a form clears the status, so the notice waits until the page has loaded.
    private void ShowImportNotice()
    {
        if (_importNotice is not { } notice || _loading || (_busy && _editor is null))
        {
            return;
        }

        (_status, _statusFailed) = notice;
        _importNotice = null;
    }

    private async Task ExportXlsForm()
    {
        if (_busy || _editor?.FormId is not { } formId || XlsForm is not { } xlsForm)
        {
            return;
        }

        var visit = _viewGeneration;
        _busy = true;
        try
        {
            var outcome = await xlsForm.ExportAsync(formId);
            if (visit != _viewGeneration)
            {
                return;
            }

            _status = outcome.Message;
            _statusFailed = !outcome.Succeeded;
            _exportDiagnostics = outcome.Diagnostics;
            ApplyStates(outcome.Issue is null ? [] : [outcome.Issue]);
            if (outcome.Workbook is { } workbook && !await SaveWorkbookAsync(workbook))
            {
                _status = $"The browser could not save {workbook.FileName}. Try Export XLSForm again.";
                _statusFailed = true;
            }
        }
        finally
        {
            if (visit == _viewGeneration)
            {
                _busy = false;
            }
        }
    }

    private async Task<bool> SaveWorkbookAsync(HonuaFormXlsFormWorkbook workbook)
    {
        try
        {
            await using var download = await Services.GetRequiredService<IJSRuntime>()
                .InvokeAsync<IJSObjectReference>("import", "./_content/Honua.Console.Shell/console-file-download.js");
            await download.InvokeVoidAsync("save", workbook.FileName, workbook.ContentType, workbook.Content);
            return true;
        }
        catch (JSException)
        {
            return false;
        }
    }

    private Task Reopen() =>
        _discardPrompt!.RunAsync(EventCallback.Factory.Create(this, () => RunCommandAsync(AskOrReopenAsync)));

    // Reopening makes a new draft the current one, so an open draft is only replaced after a question.
    private async Task<StudioFormCommandResult?> AskOrReopenAsync()
    {
        var formId = _editor!.FormId!;
        var visit = _viewGeneration;
        var workspace = await FormData.GetWorkspaceAsync();
        if (workspace.CapabilityStates is [var issue, ..])
        {
            return new StudioFormCommandResult(false, $"The Console could not check for an open draft, so nothing was reopened. {issue.Detail}", Issue: issue);
        }

        if (visit != _viewGeneration)
        {
            return null;
        }

        if (workspace.Packages.FirstOrDefault(form => form.FormId == formId)?.DraftVersion is not { } openDraft)
        {
            return await ReopenAsync(replacedDraft: null);
        }

        _status = null;
        _statusFailed = false;
        _replaceDraftDialog!.Open(
            $"Replace draft version {openDraft}?",
            EventCallback.Factory.Create(this, () => RunCommandAsync(() => ReopenAsync(openDraft))).InvokeAsync,
            $"This form already has an open draft, version {openDraft}. Reopening version {_editor.Version} makes a new draft the current one.",
            "Reopen as new draft",
            "Keep the open draft");
        return null;
    }

    private async Task<StudioFormCommandResult?> ReopenAsync(int? replacedDraft)
    {
        var formId = _editor!.FormId!;
        var result = await FormData.ReopenAsync(formId, _editor.Version);
        if (!result.Succeeded)
        {
            if (result.MayHaveHappened && replacedDraft is { } draft)
            {
                _draftsBeforeUnansweredTry.TryAdd(formId, draft);
            }

            return result;
        }

        _currentDraftVersion = null;
        return result with { ReplacedDraftVersion = _draftsBeforeUnansweredTry.Remove(formId, out var first) ? first : replacedDraft };
    }

    private Task OpenReplacedDraft() =>
        _discardPrompt!.RunAsync(EventCallback.Factory.Create(this, LoadReplacedDraftAsync));

    private async Task LoadReplacedDraftAsync()
    {
        if (_busy || _editor is not { FormId: { } formId } current || _replacedDraftVersion is not { } version)
        {
            return;
        }

        var visit = _viewGeneration;
        _busy = true;
        var load = await FormData.LoadVersionAsync(formId, version);
        if (visit != _viewGeneration)
        {
            return;
        }

        _busy = false;
        if (load.State is null)
        {
            _status = $"Draft version {version} could not be opened. {load.CapabilityStates.FirstOrDefault()?.Detail}";
            _statusFailed = true;
            return;
        }

        await RunLoadAsync(() => Task.FromResult(load));
        if (_editor is { IsPublished: false })
        {
            _status = $"Opened draft version {version}. Save it to make it the current draft again.";
            _currentDraftVersion = current.IsPublished ? null : current.Version;
        }
    }
}
