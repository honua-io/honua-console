using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Honua.Console.Shell.Validation;
using Microsoft.AspNetCore.Components;

namespace Honua.Console.Shell.Pages;

public partial class StudioReportBuilderPage : IDisposable
{
    private readonly ValidationState _validation = new();
    private readonly FormDirtyState _dirty = new();
    private DiscardChangesPrompt? _discardPrompt;
    private bool _loading;
    private bool _busy;
    private bool _attempted;
    private bool _queryInitialized;
    private string? _queryPublicationId;
    private long _viewGeneration;
    private string? _publicationIdInput;
    private StudioReportPublicationView? _publication;
    private StudioReportEditorState? _editor;
    private StudioReportCapabilityState? _bindingState;
    private IReadOnlyList<StudioReportCapabilityState> _states = [];
    private string? _status;
    private bool _statusFailed;
    private StudioReportPanelEditor? _selectedPanel;

    private enum ReportCommand { SaveContent, SaveAccess, Rollback }

    [Inject]
    private IStudioReportPublicationDataSource ReportData { get; set; } = default!;

    [Inject]
    private NavigationManager Navigation { get; set; } = default!;

    [Inject]
    private IConsoleNotificationService Notifications { get; set; } = default!;

    [SupplyParameterFromQuery(Name = "publicationId")]
    public string? PublicationId { get; set; }

    private bool HasUnsavedChanges => _dirty.IsDirty || _editor is { HasPendingAccessChange: true };

    private ConsoleAgentPageContext AgentContext =>
        ConsoleAgentPageContext.EditorContext(Navigation.Uri, HasUnsavedChanges ? 1 : 0, _busy ? 1 : 0);

    protected override async Task OnParametersSetAsync()
    {
        var publicationId = string.IsNullOrWhiteSpace(PublicationId) ? null : PublicationId.Trim();
        if (_queryInitialized && string.Equals(_queryPublicationId, publicationId, StringComparison.Ordinal))
        {
            return;
        }

        _queryInitialized = true;
        _queryPublicationId = publicationId;
        _publicationIdInput = publicationId;
        if (publicationId is null)
        {
            ResetPublicationView();
            return;
        }

        await LoadAsync(publicationId);
    }

    // An edit makes the last server findings stale, so they are dropped until the next publish.
    private void OnEdit()
    {
        _dirty.MarkDirty();
        RevalidateEdit();
    }

    // On a published report, access settings are saved by Update policy and compared with the stored ones.
    private void OnAccessEdit()
    {
        if (_editor is { IsPublished: true })
        {
            RevalidateEdit();
            return;
        }

        OnEdit();
    }

    private void RevalidateEdit()
    {
        RecomputeClientErrors();
        _validation.SetServerErrors(Array.Empty<ConsoleFieldError>());
    }

    private void RecomputeClientErrors() =>
        _validation.SetClientErrors(_editor is null
            ? Array.Empty<ConsoleFieldError>()
            : StudioReportValidator.Instance.Evaluate(_editor));

    private Task ConfirmDiscardAsync(Action discard) =>
        _discardPrompt!.RunAsync(EventCallback.Factory.Create(this, discard));

    private Task ConfirmDiscardAsync(Func<Task> discard) =>
        _discardPrompt!.RunAsync(EventCallback.Factory.Create(this, discard));

    private void NewReport()
    {
        ResetPublicationView();
        _editor = new StudioReportEditorState();
        RecomputeClientErrors();
    }

    private void ResetPublicationView()
    {
        _viewGeneration++;
        _busy = false;
        _loading = false;
        _attempted = false;
        _publication = null;
        _unconfirmed = null;
        _unconfirmedPublish = null;
        _bindingState = null;
        _states = [];
        CloseEditor();
    }

    private void CloseEditor()
    {
        _editor = null;
        _selectedPanel = null;
        _status = null;
        _statusFailed = false;
        _validation.Clear();
        _dirty.MarkClean();
    }

    private Task OpenPublicationAsync() =>
        string.IsNullOrWhiteSpace(_publicationIdInput)
            ? Task.CompletedTask
            : ConfirmDiscardAsync(() => LoadAsync(_publicationIdInput));

    private async Task LoadAsync(string publicationId)
    {
        ResetPublicationView();
        _loading = true;
        _attempted = true;
        await RunExclusiveAsync(
            () => ReportData.LoadAsync(publicationId),
            result =>
            {
                _publication = result.Publication;
                ApplyStates(result.CapabilityStates);
            });
    }

    private Task EditPublishedAsync(string publicationId) => ConfirmDiscardAsync(() =>
    {
        CloseEditor();
        return RunExclusiveAsync(() => ReportData.OpenForEditingAsync(publicationId), ShowEditor);
    });

    private void ShowEditor(StudioReportEditorLoad result)
    {
        if (result.Publication is { } publication)
        {
            _publication = publication;
            _unconfirmed = null;
        }

        _editor = result.Editor;
        ApplyStates(result.CapabilityStates);
        RecomputeClientErrors();
    }

    private void AddBinding()
    {
        _editor?.Bindings.Add(new StudioReportBindingEditor());
        OnEdit();
    }

    private void RemoveBinding(StudioReportBindingEditor binding)
    {
        _editor?.Bindings.Remove(binding);
        OnEdit();
    }

    private void AddPanel()
    {
        if (_editor is null)
        {
            return;
        }

        var panel = new StudioReportPanelEditor { VegaLiteSpec = StudioReportChartSpec.DefaultBarChart() };
        _editor.Panels.Add(panel);
        _selectedPanel = panel;
        OnEdit();
    }

    private void RemovePanel(StudioReportPanelEditor panel)
    {
        if (ReferenceEquals(panel, _selectedPanel))
        {
            _selectedPanel = null;
        }

        _editor?.Panels.Remove(panel);
        OnEdit();
    }

    private void SelectPanel(StudioReportPanelEditor? panel) => _selectedPanel = panel;

    private StudioReportPanelEditor? SelectedPanel(StudioReportEditorState editor) =>
        _selectedPanel is not null && editor.Panels.Contains(_selectedPanel) ? _selectedPanel : null;

    private static string PanelLabel(StudioReportPanelEditor panel) =>
        string.IsNullOrWhiteSpace(panel.Title) ? $"Untitled {panel.Kind}" : panel.Title;

    private Task UpdatePolicyAsync() => RunCommandAsync(
        () => ReportData.UpdatePolicyAsync(_editor!.PublicationId!, _editor.Visibility, _editor.Embeddable, _editor.ETag),
        ReportCommand.SaveAccess);

    private Task RollbackAsync(StudioReportPublicationView publication, StudioReportPublicationVersionView version) =>
        ConfirmDiscardAsync(() => RunCommandAsync(
            () => ReportData.RollbackAsync(publication.PublicationId, version.VersionId, publication.Etag),
            ReportCommand.Rollback));

    private async Task RunExclusiveAsync<T>(Func<Task<T>> read, Action<T> apply)
    {
        if (_busy)
        {
            return;
        }

        var generation = _viewGeneration;
        _busy = true;
        try
        {
            var result = await read();
            if (generation == _viewGeneration)
            {
                apply(result);
            }
        }
        finally
        {
            if (generation == _viewGeneration)
            {
                _busy = false;
                _loading = false;
            }
        }
    }

    private void ApplyCommandResult(StudioReportCommandResult result, ReportCommand command)
    {
        _status = result.Message;
        _statusFailed = !result.Succeeded;
        RecomputeClientErrors();
        _validation.SetServerErrors(StudioReportServerErrorBinder.Map(result.FieldErrors));
        if (result.Succeeded && command != ReportCommand.SaveAccess)
        {
            _dirty.MarkClean();
        }

        if (result.Publication is { } publication)
        {
            ShowPublication(publication, command);
        }

        _publication = result.Changed ?? _publication;

        ApplyStates(result.Issue is null ? [] : [result.Issue]);
    }

    private void ShowPublication(StudioReportPublicationView publication, ReportCommand command)
    {
        _publication = publication;
        _attempted = true;
        if (command == ReportCommand.Rollback)
        {
            _editor = null;
            _selectedPanel = null;
            return;
        }

        _editor?.Adopt(publication);
    }

    private static bool IsActive(StudioReportPublicationView publication) =>
        string.Equals(publication.Lifecycle, "active", StringComparison.OrdinalIgnoreCase);

    private void ApplyStates(IReadOnlyList<StudioReportCapabilityState> states)
    {
        _bindingState = states.FirstOrDefault(state =>
            string.Equals(state.State, "Missing binding", StringComparison.OrdinalIgnoreCase));
        _states = states
            .Where(state => !ReferenceEquals(state, _bindingState))
            .ToArray();
    }
}
