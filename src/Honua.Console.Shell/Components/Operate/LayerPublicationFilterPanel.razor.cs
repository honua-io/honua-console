using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

namespace Honua.Console.Shell.Components.Operate;

public partial class LayerPublicationFilterPanel : IDisposable
{
    private const int MaxExpressionLength = 4096;
    private const string DefaultLanguage = "arcgis-sql";

    [Inject] private IServiceProvider ServiceProvider { get; set; } = default!;

    [Parameter, EditorRequired]
    public int StorageLayerId { get; set; }

    [Parameter, EditorRequired]
    public IReadOnlyList<OperateLayerExposure> Exposures { get; set; } = [];

    [Parameter]
    public int DatasetFilterVersion { get; set; }

    [Parameter]
    public EventCallback<int> UnsavedCountChanged { get; set; }

    [Parameter]
    public EventCallback<int> PendingCountChanged { get; set; }

    private IHonuaPublicationFilterClient? FilterClient =>
        ServiceProvider.GetService<IHonuaPublicationFilterClient>()
        ?? ServiceProvider.GetService<IHonuaAdminOperateClient>() as IHonuaPublicationFilterClient;

    private IHonuaDiscoveryMetadataClient? DiscoveryClient =>
        ServiceProvider.GetService<IHonuaDiscoveryMetadataClient>()
        ?? ServiceProvider.GetService<IHonuaAdminOperateClient>() as IHonuaDiscoveryMetadataClient;

    private IConsoleLayerFilterOperation? DatasetFilterOp =>
        ServiceProvider.GetService<IConsoleLayerFilterOperation>();

    private enum DatasetFilterBannerTone { Info, Error }

    private sealed record DatasetFilterBanner(string Text, DatasetFilterBannerTone Tone)
    {
        public bool IsError => Tone == DatasetFilterBannerTone.Error;

        public static DatasetFilterBanner Info(string text) => new(text, DatasetFilterBannerTone.Info);

        public static DatasetFilterBanner Error(string text) => new(text, DatasetFilterBannerTone.Error);
    }

    private ConsoleConfirmDialog? _confirmDialog;
    private ElementReference _feedbackRef;
    private IReadOnlyList<PublicationFilterTarget> _targets = [];
    private string _selectedPublicationId = string.Empty;
    private string? _loadedKey;
    private int _loadedDatasetFilterVersion;
    private long _generation;
    private long _datasetBannerGeneration;
    private bool _resolving;
    private bool _loadingFilter;
    private bool _loadedFilter;
    private bool _hasFilter;
    private bool _filterUnconfirmed;
    private bool _saving;
    private bool _needsReload;
    private bool _disposed;
    private string? _discoveryError;
    private string? _filterLoadError;
    private string? _errorState;
    private string? _errorMessage;
    private string? _successMessage;
    private DatasetFilterBanner? _datasetFilterContext;

    private string _editExpression = string.Empty;
    private string _editLanguage = DefaultLanguage;
    private string _baselineExpression = string.Empty;
    private string _baselineLanguage = DefaultLanguage;
    private int _lastReportedUnsaved = -1;
    private int _lastReportedPending = -1;

    private int ChangedCount => _loadedFilter
        ? (string.Equals(_editExpression.Trim(), _baselineExpression.Trim(), StringComparison.Ordinal) ? 0 : 1)
            + (string.Equals(_editLanguage, _baselineLanguage, StringComparison.Ordinal) ? 0 : 1)
        : 0;

    private bool CanSave => !_saving && _loadedFilter && ChangedCount > 0;

    private bool CanClear => _loadedFilter && !_loadingFilter && !_saving && (_hasFilter || _filterUnconfirmed);

    protected override async Task OnParametersSetAsync()
    {
        var key = BuildKey(StorageLayerId, Exposures);
        if (string.Equals(_loadedKey, key, StringComparison.Ordinal))
        {
            if (_loadedDatasetFilterVersion != DatasetFilterVersion)
            {
                _loadedDatasetFilterVersion = DatasetFilterVersion;
                await RefreshDatasetFilterBannerAsync();
            }

            return;
        }

        _loadedKey = key;
        _loadedDatasetFilterVersion = DatasetFilterVersion;
        await ResolveAndLoadAsync();
    }

    private Task ReloadAsync() => ResolveAndLoadAsync();

    private Task ReloadSelectedFilterAsync() =>
        LoadSelectedFilterAsync(++_generation, _selectedPublicationId);

    private async Task ResolveAndLoadAsync()
    {
        var previousId = _selectedPublicationId;
        var generation = ++_generation;
        ResetState();
        if (FilterClient is null || DiscoveryClient is not { } discoveryClient)
        {
            await EmitCountsAsync();
            return;
        }

        _resolving = true;
        await EmitCountsAsync();
        try
        {
            await ResolveAndLoadSelectedAsync(discoveryClient, generation, previousId);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (generation != _generation || _disposed) return;
            _discoveryError = $"Couldn't load published layer metadata: {ex.Message}";
        }
        finally
        {
            if (generation == _generation && !_disposed)
            {
                _resolving = false;
                await EmitCountsAsync();
            }
        }
    }

    private async Task ResolveAndLoadSelectedAsync(
        IHonuaDiscoveryMetadataClient discoveryClient, long generation, string previousId)
    {
        var resolved = await ResolveTargetsAsync(discoveryClient, generation);
        if (!resolved || generation != _generation || _disposed || _targets.Count == 0) return;
        _selectedPublicationId = _targets.Any(t => string.Equals(t.PublicationId, previousId, StringComparison.Ordinal))
            ? previousId
            : _targets[0].PublicationId;
        _resolving = false;
        await LoadSelectedFilterAsync(generation, _selectedPublicationId);
    }

    private async Task<bool> ResolveTargetsAsync(IHonuaDiscoveryMetadataClient discoveryClient, long generation)
    {
        var datasetTask = ReadDatasetFilterBannerAsync();
        var discovery = await discoveryClient.ReadDiscoveryAsync(DiscoveryMetadataAddress.ForLayer(StorageLayerId));
        var banner = await datasetTask;
        if (generation != _generation || _disposed) return false;

        _datasetFilterContext = banner;
        if (discovery.Data is not { } metadata)
        {
            _discoveryError = discovery.Issue?.Detail
                ?? "honua-server did not return publication metadata for this layer.";
            return false;
        }

        var resolution = PublicationFilterTargetResolver.Resolve(Exposures, metadata.AffectedPublications);
        if (resolution.Error is { } error)
        {
            _discoveryError = error;
            return false;
        }

        _targets = resolution.Targets;
        return true;
    }

    private async Task RefreshDatasetFilterBannerAsync()
    {
        var bannerGeneration = ++_datasetBannerGeneration;
        var banner = await ReadDatasetFilterBannerAsync();
        if (bannerGeneration == _datasetBannerGeneration && !_disposed)
        {
            _datasetFilterContext = banner;
        }
    }

    private async Task<DatasetFilterBanner?> ReadDatasetFilterBannerAsync()
    {
        if (DatasetFilterOp is not { } op) return null;
        try
        {
            var result = await op.GetFilterAsync(StorageLayerId);
            if (!result.Bound)
            {
                return DatasetFilterBanner.Error($"Inherited dataset filter could not be read: {result.Detail ?? "Unavailable."}");
            }

            return result.HasFilter
                ? DatasetFilterBanner.Info($"Inherited dataset filter ({result.Language}): {result.Expression}")
                : DatasetFilterBanner.Info("No dataset-level permanent filter is currently set.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return DatasetFilterBanner.Error($"Inherited dataset filter could not be read: {ex.Message}");
        }
    }

    private void ResetState()
    {
        _targets = [];
        _selectedPublicationId = string.Empty;
        _resolving = false;
        _loadingFilter = false;
        _loadedFilter = false;
        _hasFilter = false;
        _filterUnconfirmed = false;
        _saving = false;
        _needsReload = false;
        _discoveryError = null;
        _filterLoadError = null;
        _datasetFilterContext = null;
        _editExpression = _baselineExpression = string.Empty;
        _editLanguage = _baselineLanguage = DefaultLanguage;
        ClearMessages();
    }

    private void ClearMessages()
    {
        _errorState = null;
        _errorMessage = null;
        _successMessage = null;
    }

    private async Task EmitCountsAsync()
    {
        if (_disposed) return;
        var unsaved = ChangedCount;
        if (unsaved != _lastReportedUnsaved)
        {
            _lastReportedUnsaved = unsaved;
            if (UnsavedCountChanged.HasDelegate) await UnsavedCountChanged.InvokeAsync(unsaved);
        }

        var pending = (_resolving || _loadingFilter || _saving) ? 1 : 0;
        if (pending != _lastReportedPending)
        {
            _lastReportedPending = pending;
            if (PendingCountChanged.HasDelegate) await PendingCountChanged.InvokeAsync(pending);
        }
    }

    private static string BuildKey(int storageLayerId, IReadOnlyList<OperateLayerExposure> exposures) =>
        $"{storageLayerId}|" + string.Join('|', exposures.Select(static exposure =>
            $"{exposure.Layer.CanonicalResourceId}::{exposure.Service.Name}::{exposure.Layer.ServiceLayerIndex}"));

    public void Dispose()
    {
        _disposed = true;
        ++_generation;
    }
}
