using Honua.Console.Contracts;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Honua.Console.Shell.Validation;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;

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
    private long? _importVisit; // the page visit in which a running import started
    private StudioFormEarlierDrafts _earlierDrafts = StudioFormEarlierDrafts.None;
    private ConsoleConfirmDialog? _replaceDraftDialog;
    private IReadOnlyList<HonuaFormXlsFormDiagnostic> _exportDiagnostics = [];
    private string? _status;
    private bool _statusFailed;
    private readonly ValidationState _validation = new();
    private readonly FormDirtyState _dirty = new();
    private DiscardChangesPrompt? _discardPrompt;

    private FormBuilderSelection _selection = FormBuilderSelection.ForForm();
    private FormBuilderPaletteTab _paletteTab = FormBuilderPaletteTab.FieldTypes;
    private FormBuilderInspectorTab _inspectorTab = FormBuilderInspectorTab.Basics;
    private FormBuilderFormSettingsTab _formSettingsTab = FormBuilderFormSettingsTab.General;
    private bool _previewOpen;
    private bool _inspectOpen;
    private bool _sidebarCollapsed = true;
    private bool _paletteDrawerOpen;
    private bool _inspectorDrawerOpen;
    private bool _readinessOpen;
    private bool _moreMenuOpen;
    private FormBuilderMobilePane _mobilePane = FormBuilderMobilePane.Canvas;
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

        ShowImportNotice();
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
        _importOpen = false;
        _earlierDrafts = StudioFormEarlierDrafts.None;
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
        _sidebarCollapsed = true;
        _paletteDrawerOpen = false;
        _inspectorDrawerOpen = false;
        _readinessOpen = false;
        _moreMenuOpen = false;
        _mobilePane = FormBuilderMobilePane.Canvas;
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

    private void OnOfflinePolicyReviewedChanged()
    {
        // Reviewing offline policy updates publish readiness without dirtying the saved draft or wiping server errors.
    }

    private Task RetryLoadWorkspaceAsync() => LoadWorkspaceAsync();

    private void ToggleReadinessPopover()
    {
        _readinessOpen = !_readinessOpen;
        if (_readinessOpen)
        {
            _moreMenuOpen = false;
        }
    }

    private void ToggleMoreMenu()
    {
        _moreMenuOpen = !_moreMenuOpen;
        if (_moreMenuOpen)
        {
            _readinessOpen = false;
        }
    }

    private void CloseTopbarPopovers()
    {
        _readinessOpen = false;
        _moreMenuOpen = false;
    }

    private void OnEditorKeyDown(KeyboardEventArgs e)
    {
        if (e.Key == "Escape" && (_readinessOpen || _moreMenuOpen))
        {
            CloseTopbarPopovers();
        }
    }

    private void OpenPreviewFromMenu()
    {
        _moreMenuOpen = false;
        OpenPreview();
    }

    private void OpenInspectFromMenu()
    {
        _moreMenuOpen = false;
        OpenInspect();
    }

    private Task ValidateFromMenu()
    {
        _moreMenuOpen = false;
        return Validate();
    }

    private Task ExportXlsFormFromMenu()
    {
        _moreMenuOpen = false;
        return ExportXlsForm();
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

    // False when the page moved on before the form was loaded.
    private async Task<bool> OpenForm(string formId)
    {
        var earlierDrafts = StudioFormEarlierDrafts.None;
        var loaded = await RunLoadAsync(async () =>
        {
            var visit = _viewGeneration;
            var load = await FormData.LoadAsync(formId);
            if (visit == _viewGeneration && load.State is { } opened)
            {
                _draftMemory.Forget(formId, opened.Version);
                earlierDrafts = await _draftMemory.CheckAsync(FormData, formId);
            }

            return load;
        });
        if (loaded)
        {
            _earlierDrafts = earlierDrafts;
        }

        return loaded;
    }

    private async Task<bool> RunLoadAsync(Func<Task<StudioFormEditorLoad>> load)
    {
        if (_busy)
        {
            return false;
        }

        var visit = ++_viewGeneration;
        ResetEditor();
        _busy = true;
        try
        {
            var result = await load();
            if (visit != _viewGeneration)
            {
                return false;
            }

            ShowLoadedForm(result);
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

        return true;
    }

    private void ShowLoadedForm(StudioFormEditorLoad load)
    {
        ApplyStates(load.CapabilityStates);
        _editor = load.State;
        HydrateEmptySections();
        _validation.Clear();
        _dirty.MarkClean();
        RecomputeClientErrors();
        BindServerErrors();
        SelectInitialTarget();
    }

    private void HydrateEmptySections()
    {
        _emptySections.Clear();
        if (_editor?.OriginalDocument?.Sections is not { Length: > 0 } sections)
        {
            return;
        }

        var populatedLabels = _editor.Fields
            .Select(f => f.Group?.Trim())
            .Where(g => !string.IsNullOrEmpty(g))
            .ToHashSet(StringComparer.Ordinal);
        foreach (var section in sections)
        {
            var label = FormBuilderMetadataCodec.ResolveSectionLabel(section);
            if (!string.IsNullOrEmpty(label)
                && !populatedLabels.Contains(label)
                && !_emptySections.Contains(label, StringComparer.Ordinal))
            {
                _emptySections.Add(label);
            }
        }
    }

    private Task BackToList() =>
        _discardPrompt!.RunAsync(EventCallback.Factory.Create(this, LeaveEditorAsync));

    private async Task LeaveEditorAsync()
    {
        BeginVisit();
        await LoadWorkspaceAsync();
        ShowImportNotice();
    }

    private Task Validate() => RunCommandAsync(async () => await FormData.ValidateAsync(_editor!));

    private Task Publish() => RunCommandAsync(async () =>
    {
        var result = await FormData.PublishAsync(_editor!);
        if (result is { Succeeded: true, State: { FormId: { } formId } published })
        {
            _draftMemory.Forget(formId, published.Version);
        }

        return result;
    });

    private async Task RunCommandAsync(Func<Task<StudioFormCommandResult?>> command)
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
            if (visit != _viewGeneration || result is null)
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
        _earlierDrafts = result.EarlierDrafts ?? _earlierDrafts;

        if (result.State is not null)
        {
            _editor = result.State;
            HydrateEmptySections();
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

    private bool HasAnyBanner(StudioFormEditorState editor) =>
        !string.IsNullOrEmpty(_status)
        || !_earlierDrafts.IsEmpty
        || _exportDiagnostics.Count > 0
        || _validation.HasBlockingClientErrors
        || editor.LastValidation is not null;

    private void ToggleSidebarPreference() => _sidebarCollapsed = !_sidebarCollapsed;

    private void TogglePaletteDrawer()
    {
        _paletteDrawerOpen = !_paletteDrawerOpen;
        if (_paletteDrawerOpen)
        {
            _inspectorDrawerOpen = false;
        }
    }

    private void ToggleInspectorDrawer()
    {
        _inspectorDrawerOpen = !_inspectorDrawerOpen;
        if (_inspectorDrawerOpen)
        {
            _paletteDrawerOpen = false;
        }
    }

    private void CloseDrawers()
    {
        _paletteDrawerOpen = false;
        _inspectorDrawerOpen = false;
    }

    private void SetMobilePane(FormBuilderMobilePane pane) => _mobilePane = pane;

    private void DismissStatus()
    {
        _status = null;
        _statusFailed = false;
    }

    private enum FormBuilderMobilePane
    {
        Fields,
        Canvas,
        Inspector
    }
}
