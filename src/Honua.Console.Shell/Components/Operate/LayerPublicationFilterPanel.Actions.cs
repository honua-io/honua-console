using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace Honua.Console.Shell.Components.Operate;

public partial class LayerPublicationFilterPanel
{
    private Task OnTargetChangedAsync(ChangeEventArgs args)
    {
        var nextId = args.Value?.ToString() ?? string.Empty;
        if (_saving || string.Equals(_selectedPublicationId, nextId, StringComparison.Ordinal))
        {
            return Task.CompletedTask;
        }

        if (ChangedCount > 0 && _confirmDialog is not null)
        {
            var generation = _generation;
            _confirmDialog.Open(
                title: "Discard unsaved definition query changes?",
                onConfirm: () => generation == _generation ? SwitchTargetAsync(nextId) : Task.CompletedTask,
                body: "Switching published layers discards your unsaved definition query edits for the current target.",
                confirmLabel: "Discard changes");
            return Task.CompletedTask;
        }

        return SwitchTargetAsync(nextId);
    }

    private async Task SwitchTargetAsync(string nextId)
    {
        _selectedPublicationId = nextId;
        var generation = ++_generation;
        ClearMessages();
        _needsReload = false;
        _loadedFilter = false;
        _filterLoadError = null;
        _filterUnconfirmed = false;
        await LoadSelectedFilterAsync(generation, nextId);
    }

    private async Task LoadSelectedFilterAsync(long generation, string publicationId)
    {
        if (FilterClient is not { } client) return;
        if (!PublicationFilterTargetResolver.IsValidPublicationId(publicationId))
        {
            _filterLoadError = "Invalid published layer identifier.";
            return;
        }

        _loadingFilter = true;
        _loadedFilter = false;
        _filterLoadError = null;
        await EmitCountsAsync();
        try
        {
            var result = await client.GetPublicationFilterAsync(publicationId);
            if (generation != _generation || _disposed) return;
            if (result.Data is { } data) ApplyServerFilter(data.PermanentFilter);
            else _filterLoadError = result.Issue?.Detail ?? "honua-server did not return a definition query for this published layer.";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (generation != _generation || _disposed) return;
            _filterLoadError = $"Couldn't load definition query: {ex.Message}";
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
        _filterUnconfirmed = false;
        _editExpression = _baselineExpression = filter?.Expression ?? string.Empty;
        _editLanguage = _baselineLanguage = string.IsNullOrWhiteSpace(filter?.Language) ? DefaultLanguage : filter!.Language!;
        _filterLoadError = null;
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

    private sealed record FilterWriteRequest(long Generation, string PublicationId, HonuaAdminPermanentFilter? Filter);

    private async Task WriteAsync(string publicationId, HonuaAdminPermanentFilter? filter)
    {
        if (_saving || FilterClient is not { } client || !PublicationFilterTargetResolver.IsValidPublicationId(publicationId)) return;
        var request = new FilterWriteRequest(_generation, publicationId, filter);
        _saving = true;
        ClearMessages();
        await EmitCountsAsync();
        try
        {
            await SubmitFilterUpdateAsync(client, request);
        }
        finally
        {
            if (request.Generation == _generation && !_disposed)
            {
                _saving = false;
                await EmitCountsAsync();
                StateHasChanged();
                await FocusFeedbackAsync();
            }
        }
    }

    private async Task SubmitFilterUpdateAsync(IHonuaPublicationFilterClient client, FilterWriteRequest request)
    {
        try
        {
            var result = await client.UpdatePublicationFilterAsync(
                request.PublicationId, new HonuaAdminLayerFilterUpdate { PermanentFilter = request.Filter });
            if (request.Generation != _generation || _disposed) return;
            if (result.Data is { } updated)
            {
                ApplyServerFilter(updated.PermanentFilter);
                _successMessage = request.Filter is null ? "Cleared the per-layer definition query." : "Saved the per-layer definition query.";
                return;
            }

            var outcome = result.Issue?.AsWriteOutcome();
            _errorState = outcome?.State ?? result.Issue?.State ?? "Not saved";
            _errorMessage = outcome?.Detail ?? result.Issue?.Detail ?? "honua-server did not accept the definition query.";
            _filterUnconfirmed = outcome is null || outcome.LeavesChangeOpen;
            _needsReload = _filterUnconfirmed;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (request.Generation != _generation || _disposed) return;
            _errorState = "Not confirmed";
            _errorMessage = $"Couldn't save definition query: {ex.Message}";
            _filterUnconfirmed = true;
            _needsReload = true;
        }
    }

    private async Task FocusFeedbackAsync()
    {
        if (_errorMessage is null && _successMessage is null) return;
        try
        {
            await _feedbackRef.FocusAsync();
        }
        catch (Exception ex) when (ex is JSException or InvalidOperationException)
        {
            // Focus hint is best-effort when running without a live browser element.
        }
    }
}
