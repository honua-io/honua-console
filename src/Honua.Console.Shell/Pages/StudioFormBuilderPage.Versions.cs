using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

namespace Honua.Console.Shell.Pages;

// XLSForm import and export, and reopening: the commands that move between a form's versions.
public partial class StudioFormBuilderPage
{
    private readonly StudioFormDraftMemory _draftMemory = new();
    private (string Message, bool Failed)? _importNotice;

    private bool IsImporting => _importVisit is not null;

    private void ToggleImport() => _importOpen = !_importOpen && !IsImporting;

    private async Task OpenImportedForm(StudioFormXlsFormOutcome outcome)
    {
        if (_editor is null)
        {
            await LoadWorkspaceAsync();
        }

        var formId = outcome.FormId!;
        var earlierDrafts = await _draftMemory.CheckAsync(FormData, formId, outcome.ReplacedDraftVersion);
        if (_viewGeneration == _importVisit && await OpenForm(formId))
        {
            _status = _editor is null ? $"{outcome.Message}{DescribeEarlierDrafts(formId, earlierDrafts)}" : outcome.Message;
            _statusFailed = false;
            return;
        }

        _importNotice = ($"{outcome.Message} Open it from the forms list.{DescribeEarlierDrafts(formId, earlierDrafts)}", false);
        ShowImportNotice();
    }

    private void KeepDraftsBeforeImport(StudioFormXlsFormOutcome outcome)
    {
        foreach (var (formId, draft) in outcome.DraftsBeforeUnansweredImport)
        {
            _draftMemory.Remember(formId, draft);
        }

        if (_viewGeneration != _importVisit)
        {
            _importNotice = ($"XLSForm import: {outcome.Message}", true);
            ShowImportNotice();
        }
    }

    private string DescribeEarlierDrafts(string formId, StudioFormEarlierDrafts drafts)
    {
        var open = _editor?.FormId == formId ? _editor.Version : (int?)null;
        var sentences = drafts.Versions.Select(version => version == open
            ? $" The draft you have open, version {version}, is no longer the current draft of this form. Save it to make it the current draft again."
            : $" Draft version {version} is no longer the current draft of that form. It is still stored on the server.");
        return string.Concat(sentences.Append(drafts.Problem is null ? "" : $" {drafts.Problem}"));
    }

    private Task Save() => RunCommandAsync(async () =>
    {
        var form = _editor!;
        if (!form.IsExistingPackage)
        {
            return await FormData.SaveDraftAsync(form);
        }

        var formId = form.FormId!;
        var (currentDraft, issue) = await ReadCurrentDraftAsync(formId);
        var otherDraft = currentDraft == form.Version ? null : currentDraft;
        _draftMemory.Remember(formId, otherDraft);
        var result = await FormData.SaveDraftAsync(form);
        if (!result.Succeeded)
        {
            return result;
        }

        _draftMemory.Forget(formId, form.Version);
        return result with
        {
            EarlierDrafts = issue is null
                ? await _draftMemory.CheckAsync(FormData, formId, otherDraft)
                : StudioFormDraftMemory.NotChecked(formId, issue)
        };
    });

    private async Task<(int? Draft, StudioFormCapabilityState? Issue)> ReadCurrentDraftAsync(string formId)
    {
        var workspace = await FormData.GetWorkspaceAsync();
        return (
            workspace.Packages.FirstOrDefault(form => form.FormId == formId)?.DraftVersion,
            workspace.CapabilityStates.FirstOrDefault());
    }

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
        catch (Exception ex) when (ex is JSException or JSDisconnectedException or InvalidOperationException)
        {
            return false;
        }
    }

    private Task Reopen() =>
        _discardPrompt!.RunAsync(EventCallback.Factory.Create(this, () => RunCommandAsync(() => AskOrReopenAsync(confirmedDraft: null))));

    // Reopening makes a new draft the current one, so an open draft is only replaced after a question that names it.
    private async Task<StudioFormCommandResult?> AskOrReopenAsync(int? confirmedDraft)
    {
        var (formId, reopened) = (_editor!.FormId!, _editor.Version);
        var visit = _viewGeneration;
        var (openDraft, issue) = await ReadCurrentDraftAsync(formId);
        if (issue is not null)
        {
            return new StudioFormCommandResult(false, $"The Console could not check for an open draft, so nothing was reopened. {issue.Detail}", Issue: issue);
        }

        if (visit != _viewGeneration)
        {
            return null;
        }

        if (openDraft is { } draft && draft != confirmedDraft)
        {
            AskToReplace(draft);
            return null;
        }

        _draftMemory.Remember(formId, openDraft);
        var result = await FormData.ReopenAsync(formId, reopened);
        return result.Succeeded
            ? result with { EarlierDrafts = await _draftMemory.CheckAsync(FormData, formId, openDraft) }
            : result;
    }

    private void AskToReplace(int openDraft)
    {
        _status = null;
        _statusFailed = false;
        _replaceDraftDialog!.Open(
            $"Replace draft version {openDraft}?",
            EventCallback.Factory.Create(this, () => RunCommandAsync(() => AskOrReopenAsync(openDraft))).InvokeAsync,
            $"This form already has an open draft, version {openDraft}. Reopening version {_editor!.Version} makes a new draft the current one.",
            "Reopen as new draft",
            "Keep the open draft");
    }

    private Task OpenEarlierDraft(int version) =>
        _discardPrompt!.RunAsync(EventCallback.Factory.Create(this, () => LoadEarlierDraftAsync(version)));

    private async Task LoadEarlierDraftAsync(int version)
    {
        if (_busy || _editor?.FormId is not { } formId)
        {
            return;
        }

        var visit = _viewGeneration;
        _busy = true;
        StudioFormEditorLoad load;
        StudioFormEarlierDrafts drafts;
        try
        {
            load = await FormData.LoadVersionAsync(formId, version);
            drafts = load.State is null ? _earlierDrafts : await _draftMemory.CheckAsync(FormData, formId);
        }
        finally
        {
            if (visit == _viewGeneration)
            {
                _busy = false;
            }
        }

        if (visit != _viewGeneration)
        {
            return;
        }

        if (load.State is null)
        {
            _status = $"Draft version {version} could not be opened. {load.CapabilityStates.FirstOrDefault()?.Detail}";
            _statusFailed = true;
            return;
        }

        await RunLoadAsync(() => Task.FromResult(load));
        ShowEarlierDraftOpened(version, drafts);
    }

    private void ShowEarlierDraftOpened(int version, StudioFormEarlierDrafts drafts)
    {
        _earlierDrafts = drafts with { Versions = [.. drafts.Versions.Where(draft => draft != version)] };
        if (_editor is { IsPublished: false })
        {
            _status = $"Opened draft version {version}.{(drafts.Versions.Contains(version) ? " Save it to make it the current draft again." : "")}";
        }
    }
}
