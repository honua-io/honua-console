using Honua.Console.Contracts;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Honua.Console.Shell.Validation;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

namespace Honua.Console.Shell.Pages;

public partial class StudioFormBuilderPage : IDisposable
{
    [Inject]
    private IStudioFormPackageDataSource FormData { get; set; } = default!;

    [Inject]
    private IServiceProvider Services { get; set; } = default!;

    [Inject]
    private NavigationManager Navigation { get; set; } = default!;

    [Parameter]
    [SupplyParameterFromQuery(Name = "formId")]
    public string? FormIdParameter { get; set; }

    private ConsoleAgentPageContext AgentContext =>
        ConsoleAgentPageContext.EditorContext(Navigation.Uri, _dirty.IsDirty ? 1 : 0, _busy ? 1 : 0);

    private IStudioFormXlsFormDataSource? XlsForm => Services.GetService<IStudioFormXlsFormDataSource>();

    private IConsoleLayerFieldsOperation? LayerFieldsOp => Services.GetService<IConsoleLayerFieldsOperation>();

    private IConsolePublicationNavigationSource? PublicationNav => Services.GetService<IConsolePublicationNavigationSource>();

    private bool _loading = true;
    private bool _busy;
    private bool _queryInitialized;
    private string? _queryFormId;
    private long _viewGeneration;
    private StudioFormWorkspace _workspace = new([], []);
    private StudioFormCapabilityState? _bindingState;
    private IReadOnlyList<StudioFormCapabilityState> _states = [];
    private StudioFormEditorState? _editor;
    private bool _importOpen;
    private bool _importBusy;
    private IReadOnlyList<HonuaFormXlsFormDiagnostic> _exportDiagnostics = [];
    private string? _status;
    private bool _statusFailed;
    private readonly ValidationState _validation = new();
    private readonly FormDirtyState _dirty = new();
    private ConsoleConfirmDialog? _discardConfirm;

    private FormBuilderSelection _selection = FormBuilderSelection.ForForm();
    private FormBuilderPaletteTab _paletteTab = FormBuilderPaletteTab.FieldTypes;
    private FormBuilderInspectorTab _inspectorTab = FormBuilderInspectorTab.Basics;
    private FormBuilderFormSettingsTab _formSettingsTab = FormBuilderFormSettingsTab.General;
    private bool _previewOpen;
    private bool _inspectOpen;
    private readonly List<string> _emptySections = [];
    private readonly Dictionary<string, FormBuilderSectionMeta> _sectionMeta = new(StringComparer.Ordinal);

    private IReadOnlyList<ConsoleLayerField> _layerFields = [];
    private bool _layerFieldsLoading;
    private string? _layerFieldsDetail;
    private IReadOnlyList<string> _availableServices = [];

    private FormBuilderFieldPreset? _dragPreset;
    private ConsoleLayerField? _dragLayerColumn;
    private int? _dragFieldIndex;

    protected override async Task OnParametersSetAsync()
    {
        var formId = string.IsNullOrWhiteSpace(FormIdParameter) ? null : FormIdParameter;
        if (_queryInitialized && string.Equals(_queryFormId, formId, StringComparison.Ordinal))
        {
            return;
        }

        _queryInitialized = true;
        _queryFormId = formId;
        var visit = BeginVisit();
        await LoadWorkspaceAsync();
        if (visit == _viewGeneration && formId is not null && _bindingState is null
            && _workspace.Packages.Any(package =>
                string.Equals(package.FormId, formId, StringComparison.Ordinal)))
        {
            await OpenForm(formId);
        }
    }

    public void Dispose() => _viewGeneration++;

    private long BeginVisit()
    {
        _viewGeneration++;
        _busy = false;
        _workspace = new([], []);
        _bindingState = null;
        _states = [];
        ResetEditor();
        return _viewGeneration;
    }

    private void ResetEditor()
    {
        _editor = null;
        _exportDiagnostics = [];
        _status = null;
        _statusFailed = false;
        _validation.Clear();
        _dirty.MarkClean();
        _selection = FormBuilderSelection.ForForm();
        _inspectorTab = FormBuilderInspectorTab.Basics;
        _formSettingsTab = FormBuilderFormSettingsTab.General;
        _previewOpen = false;
        _inspectOpen = false;
        _emptySections.Clear();
        _sectionMeta.Clear();
        _layerFields = [];
        _layerFieldsDetail = null;
        _layerFieldsLoading = false;
        ClearDragState();
    }

    private void OnEdit()
    {
        _dirty.MarkDirty();
        RecomputeClientErrors();
        _validation.SetServerErrors(Array.Empty<ConsoleFieldError>());
    }

    private void RecomputeClientErrors() =>
        _validation.SetClientErrors(_editor is null
            ? Array.Empty<ConsoleFieldError>()
            : StudioFormValidator.Instance.Evaluate(_editor));

    private void BindServerErrors() =>
        _validation.SetServerErrors(_editor is null
            ? Array.Empty<ConsoleFieldError>()
            : StudioFormServerErrorBinder.Map(_editor, _editor.LastValidation));

    private async Task LoadWorkspaceAsync()
    {
        var visit = _viewGeneration;
        _loading = true;
        try
        {
            var workspace = await FormData.GetWorkspaceAsync();
            if (visit != _viewGeneration)
            {
                return;
            }

            _workspace = workspace;
            ApplyStates(workspace.CapabilityStates);
        }
        finally
        {
            if (visit == _viewGeneration)
            {
                _loading = false;
            }
        }
    }

    private Task NewForm() => RunLoadAsync(() => FormData.LoadAsync(null));

    private Task OpenForm(string formId) => RunLoadAsync(() => FormData.LoadAsync(formId));

    private async Task RunLoadAsync(Func<Task<StudioFormEditorLoad>> load)
    {
        if (_busy)
        {
            return;
        }

        var visit = ++_viewGeneration;
        ResetEditor();
        _busy = true;
        try
        {
            var result = await load();
            if (visit != _viewGeneration)
            {
                return;
            }

            ApplyStates(result.CapabilityStates);
            _editor = result.State;
            _validation.Clear();
            _dirty.MarkClean();
            RecomputeClientErrors();
            BindServerErrors();
            SelectInitialTarget();
        }
        finally
        {
            if (visit == _viewGeneration)
            {
                _busy = false;
            }
        }

        if (visit == _viewGeneration && _editor is not null)
        {
            _ = LoadSchemaAndServicesInBackgroundAsync(visit);
        }
    }

    private async Task BackToList()
    {
        if (_dirty.IsDirty && _discardConfirm is not null)
        {
            _discardConfirm.Open(
                "Discard unsaved form changes?",
                LeaveEditorAsync,
                body: "You have unsaved form changes. Going back to forms will discard them.",
                confirmLabel: "Discard changes",
                cancelLabel: "Keep editing");
            return;
        }

        await LeaveEditorAsync();
    }

    private async Task LeaveEditorAsync()
    {
        BeginVisit();
        await LoadWorkspaceAsync();
        StateHasChanged();
    }

    private void ToggleImport() => _importOpen = !_importOpen && !_importBusy;

    private async Task OpenImportedForm(StudioFormXlsFormOutcome outcome)
    {
        _importOpen = false;
        _importBusy = false;
        await LoadWorkspaceAsync();
        await OpenForm(outcome.FormId!);
        _status = outcome.Message;
        _statusFailed = false;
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

    private Task Save() => RunCommandAsync(() => FormData.SaveDraftAsync(_editor!));

    private Task Validate() => RunCommandAsync(() => FormData.ValidateAsync(_editor!));

    private Task Publish() => RunCommandAsync(() => FormData.PublishAsync(_editor!));

    private Task Reopen() => RunCommandAsync(() => FormData.ReopenAsync(_editor!.FormId!, _editor.Version));

    private async Task RunCommandAsync(Func<Task<StudioFormCommandResult>> command)
    {
        if (_busy || _editor is null)
        {
            return;
        }

        var visit = _viewGeneration;
        _busy = true;
        _exportDiagnostics = [];
        try
        {
            var result = await command();
            if (visit != _viewGeneration)
            {
                return;
            }

            ApplyCommandResult(result);
        }
        finally
        {
            if (visit == _viewGeneration)
            {
                _busy = false;
            }
        }
    }

    private void ApplyCommandResult(StudioFormCommandResult result)
    {
        _status = result.Message;
        _statusFailed = !result.Succeeded;

        if (result.State is not null)
        {
            _editor = result.State;
            ClampFieldSelection();
        }

        RecomputeClientErrors();
        BindServerErrors();
        if (result.Succeeded)
        {
            _dirty.MarkClean();
        }

        ApplyStates(result.Issue is null ? [] : [result.Issue]);
    }

    private void ApplyStates(IReadOnlyList<StudioFormCapabilityState> states)
    {
        _bindingState = states.FirstOrDefault(state =>
            string.Equals(state.State, "Missing binding", StringComparison.OrdinalIgnoreCase));
        _states = states.Where(state => !ReferenceEquals(state, _bindingState)).ToArray();
    }

    private bool HasAnyBanner(StudioFormEditorState editor, StudioFormPublishReadiness readiness) =>
        !string.IsNullOrEmpty(_status)
        || _exportDiagnostics.Count > 0
        || _validation.HasBlockingClientErrors
        || (!editor.IsPublished && !readiness.CanPublish)
        || editor.LastValidation is not null;
}
