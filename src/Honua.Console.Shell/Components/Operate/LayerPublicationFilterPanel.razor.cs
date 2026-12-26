using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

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

    private sealed record DatasetFilterBanner(string Text, bool IsError);

    private ConsoleConfirmDialog? _confirmDialog;
    private IReadOnlyList<PublicationFilterTarget> _targets = [];
    private string _selectedPublicationId = string.Empty;
    private string? _loadedKey;
    private long _generation;
    private bool _resolving;
    private bool _loadingFilter;
    private bool _loadedFilter;
    private bool _hasFilter;
    private bool _saving;
    private bool _needsReload;
    private bool _disposed;
    private string? _loadError;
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
        ? (_editExpression == _baselineExpression ? 0 : 1) + (_editLanguage == _baselineLanguage ? 0 : 1)
        : 0;

    private bool CanClear => _loadedFilter && !_loadingFilter && !_saving && _hasFilter;

    protected override async Task OnParametersSetAsync()
    {
        var key = BuildKey(StorageLayerId, Exposures);
        if (string.Equals(_loadedKey, key, StringComparison.Ordinal))
        {
            return;
        }

        _loadedKey = key;
        await ResolveAndLoadAsync();
    }

    private Task ReloadAsync() => ResolveAndLoadAsync();

    private async Task ResolveAndLoadAsync()
    {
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
            var datasetTask = ReadDatasetFilterBannerAsync();
            var discovery = await discoveryClient.ReadDiscoveryAsync(DiscoveryMetadataAddress.ForLayer(StorageLayerId));
            var banner = await datasetTask;
            if (generation != _generation || _disposed) return;

            _datasetFilterContext = banner;
            if (discovery.Data is not { } metadata)
            {
                _loadError = discovery.Issue?.Detail
                    ?? "honua-server did not return publication metadata for this layer.";
                return;
            }

            var resolution = PublicationFilterTargetResolver.Resolve(Exposures, metadata.AffectedPublications);
            if (resolution.Error is { } error)
            {
                _loadError = error;
                return;
            }

            _targets = resolution.Targets;
            if (_targets.Count == 0)
            {
                return;
            }

            _selectedPublicationId = _targets.Any(t => string.Equals(t.PublicationId, _selectedPublicationId, StringComparison.Ordinal))
                ? _selectedPublicationId
                : _targets[0].PublicationId;
            _resolving = false;
            await LoadSelectedFilterAsync(generation, _selectedPublicationId);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (generation != _generation || _disposed) return;
            _loadError = $"Couldn't load published layer metadata: {ex.Message}";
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

    private async Task<DatasetFilterBanner?> ReadDatasetFilterBannerAsync()
    {
        if (DatasetFilterOp is not { } op) return null;
        try
        {
            var result = await op.GetFilterAsync(StorageLayerId);
            if (!result.Bound)
            {
                return new($"Inherited dataset filter could not be read: {result.Detail ?? "Unavailable."}", IsError: true);
            }
            return result.HasFilter
                ? new($"Inherited dataset filter ({result.Language}): {result.Expression}", IsError: false)
                : new("No dataset-level permanent filter is currently set.", IsError: false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new($"Inherited dataset filter could not be read: {ex.Message}", IsError: true);
        }
    }

    private async Task OnTargetChangedAsync(ChangeEventArgs args)
    {
        var nextId = args.Value?.ToString() ?? string.Empty;
        if (_saving || string.Equals(_selectedPublicationId, nextId, StringComparison.Ordinal)) return;
        _selectedPublicationId = nextId;
        var generation = ++_generation;
        ClearMessages();
        _needsReload = false;
        _loadedFilter = false;
        await LoadSelectedFilterAsync(generation, nextId);
    }

    private async Task LoadSelectedFilterAsync(long generation, string publicationId)
    {
        if (FilterClient is not { } client) return;
        if (!PublicationFilterTargetResolver.IsValidPublicationId(publicationId))
        {
            _loadError = "Invalid published layer identifier.";
            return;
        }
        _loadingFilter = true;
        _loadedFilter = false;
        await EmitCountsAsync();
        try
        {
            var result = await client.GetPublicationFilterAsync(publicationId);
            if (generation != _generation || _disposed) return;
            if (result.Data is { } data) ApplyServerFilter(data.PermanentFilter);
            else _loadError = result.Issue?.Detail ?? "honua-server did not return a definition query for this published layer.";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (generation != _generation || _disposed) return;
            _loadError = $"Couldn't load definition query: {ex.Message}";
        }
        finally
        {
            if (generation == _generation && !_disposed)
            {
                _loadingFilter = false;
                await EmitCountsAsync();
            }
        }
    }

    private void ApplyServerFilter(HonuaAdminPermanentFilter? filter)
    {
        _loadedFilter = true;
        _hasFilter = filter is not null;
        _editExpression = _baselineExpression = filter?.Expression ?? string.Empty;
        _editLanguage = _baselineLanguage = string.IsNullOrWhiteSpace(filter?.Language) ? DefaultLanguage : filter!.Language!;
        _loadError = null;
        _needsReload = false;
    }

    private Task OnLanguageChangedAsync(ChangeEventArgs args)
    {
        ClearMessages();
        _editLanguage = args.Value?.ToString() ?? DefaultLanguage;
        return EmitCountsAsync();
    }

    private Task OnExpressionChangedAsync(ChangeEventArgs args)
    {
        ClearMessages();
        _editExpression = args.Value?.ToString() ?? string.Empty;
        return EmitCountsAsync();
    }

    private Task ResetAsync()
    {
        if (_saving) return Task.CompletedTask;
        _editExpression = _baselineExpression;
        _editLanguage = _baselineLanguage;
        ClearMessages();
        return EmitCountsAsync();
    }

    private void ConfirmClear()
    {
        if (_confirmDialog is null || !CanClear) return;
        var generation = _generation;
        var publicationId = _selectedPublicationId;
        _confirmDialog.Open(
            title: "Clear this layer's definition query?",
            onConfirm: () => generation == _generation ? WriteAsync(publicationId, null) : Task.CompletedTask,
            body: "This removes the definition query from this published layer only. Any dataset-level filter stays active.",
            confirmLabel: "Clear definition query");
    }

    private Task SaveAsync()
    {
        ClearMessages();
        var trimmed = _editExpression.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            _errorState = "Invalid";
            _errorMessage = "Enter a definition query expression, or use Clear definition query to remove the saved filter.";
            return Task.CompletedTask;
        }

        if (trimmed.Length > MaxExpressionLength)
        {
            _errorState = "Invalid";
            _errorMessage = $"Definition query expression must be {MaxExpressionLength} characters or fewer.";
            return Task.CompletedTask;
        }

        return WriteAsync(_selectedPublicationId, new HonuaAdminPermanentFilter
        {
            Expression = trimmed,
            Language = string.IsNullOrWhiteSpace(_editLanguage) ? DefaultLanguage : _editLanguage,
        });
    }

    private async Task WriteAsync(string publicationId, HonuaAdminPermanentFilter? filter)
    {
        if (_saving || FilterClient is not { } client || !PublicationFilterTargetResolver.IsValidPublicationId(publicationId)) return;
        var generation = _generation;
        _saving = true;
        ClearMessages();
        await EmitCountsAsync();
        try
        {
            var result = await client.UpdatePublicationFilterAsync(
                publicationId, new HonuaAdminLayerFilterUpdate { PermanentFilter = filter });
            if (generation != _generation || _disposed) return;
            if (result.Data is { } updated)
            {
                ApplyServerFilter(updated.PermanentFilter);
                _successMessage = filter is null ? "Cleared the per-layer definition query." : "Saved the per-layer definition query.";
                return;
            }
            var outcome = result.Issue?.AsWriteOutcome();
            _errorState = outcome?.State ?? result.Issue?.State ?? "Not saved";
            _errorMessage = outcome?.Detail ?? result.Issue?.Detail ?? "honua-server did not accept the definition query.";
            _needsReload = outcome is null || outcome.LeavesChangeOpen;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (generation != _generation || _disposed) return;
            _errorState = "Not confirmed";
            _errorMessage = $"Couldn't save definition query: {ex.Message}";
            _needsReload = true;
        }
        finally
        {
            if (generation == _generation && !_disposed)
            {
                _saving = false;
                await EmitCountsAsync();
                StateHasChanged();
            }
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
        _saving = false;
        _needsReload = false;
        _loadError = null;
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
