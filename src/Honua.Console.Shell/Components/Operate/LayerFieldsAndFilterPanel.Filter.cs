using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;

namespace Honua.Console.Shell.Components.Operate;

public partial class LayerFieldsAndFilterPanel
{
    private ConsoleLayerFilter _filter = ConsoleLayerFilter.Unbound("Loading…");
    private string _editFilterExpression = string.Empty;
    private string _editFilterLanguage = "arcgis-sql";
    private string _baselineFilterExpression = string.Empty;
    private string _baselineFilterLanguage = "arcgis-sql";
    private bool _savingFilter;
    private bool _filterUnconfirmed;
    private ConsoleSetLayerFilterResult? _filterResult;
    private ConsoleConfirmDialog? _confirmDialog;

    private bool CanClearFilter => !_savingFilter && (_filter.HasFilter || _filterUnconfirmed);

    private int FilterChangedCount => ShowFilter && _filter.Bound
        ? (_editFilterExpression == _baselineFilterExpression ? 0 : 1)
            + (_editFilterLanguage == _baselineFilterLanguage ? 0 : 1)
        : 0;

    private void ResetFilterState()
    {
        _filter = ConsoleLayerFilter.Unbound("Loading…");
        _editFilterExpression = _baselineFilterExpression = string.Empty;
        _editFilterLanguage = _baselineFilterLanguage = "arcgis-sql";
        _savingFilter = _filterUnconfirmed = false;
        _filterResult = null;
    }

    private void ApplyLoadedFilter(ConsoleLayerFilter filter)
    {
        _filter = filter;
        if (filter.Bound)
        {
            _editFilterExpression = _baselineFilterExpression = filter.Expression;
            _editFilterLanguage = _baselineFilterLanguage = filter.Language;
        }
    }

    private Task OnFilterLanguageChangedAsync(ChangeEventArgs args)
    {
        _editFilterLanguage = args.Value?.ToString() ?? "arcgis-sql";
        return EmitCountsAsync();
    }

    private Task OnFilterExpressionChangedAsync(ChangeEventArgs args)
    {
        _editFilterExpression = args.Value?.ToString() ?? string.Empty;
        return EmitCountsAsync();
    }

    private Task InsertFieldChipAsync(string fieldName)
    {
        if (string.IsNullOrWhiteSpace(fieldName)) return Task.CompletedTask;
        if (string.IsNullOrWhiteSpace(_editFilterExpression)) _editFilterExpression = fieldName;
        else if (char.IsWhiteSpace(_editFilterExpression[^1]) || _editFilterExpression[^1] == '(') _editFilterExpression += fieldName;
        else _editFilterExpression += " " + fieldName;
        return EmitCountsAsync();
    }

    private enum FilterWriteOperation { Save, Clear }

    private Task SaveFilterAsync() => WriteFilterAsync(FilterWriteOperation.Save);

    private void ConfirmClearFilter()
    {
        if (_confirmDialog is null || !CanClearFilter) return;
        var generation = _generation;
        _confirmDialog.Open(
            title: "Clear the permanent filter?",
            onConfirm: () => generation == _generation ? WriteFilterAsync(FilterWriteOperation.Clear) : Task.CompletedTask,
            body: "This removes the stored filter from this layer. Copy the expression first if you may need it again.",
            confirmLabel: "Clear filter");
    }

    private sealed record FilterWriteSnapshot(long Generation, string Expression, string Language)
    {
        public required FilterWriteOperation Operation { get; init; }

        public bool IsStored { get; init; }
    }

    private Task WriteFilterAsync(FilterWriteOperation operation)
    {
        if (LayerFilter is not { } filterOp || _savingFilter) return Task.CompletedTask;
        var layerId = LayerId;
        var snapshot = new FilterWriteSnapshot(_generation, _editFilterExpression, _editFilterLanguage) { Operation = operation };
        _filterResult = null;
        var failureMessage = operation == FilterWriteOperation.Clear ? "Couldn't clear the filter" : "Couldn't save the filter";
        return RunGuardedAsync(
            async () =>
            {
                var result = operation == FilterWriteOperation.Clear
                    ? await filterOp.ClearFilterAsync(layerId)
                    : await filterOp.SaveFilterAsync(layerId, new ConsoleLayerFilterDraft(snapshot.Expression, snapshot.Language));
                if (snapshot.Generation != _generation) return;
                _filterResult = result;
                _filterUnconfirmed = !result.Succeeded && (_filterUnconfirmed || result.IsOutcomeOpen);
                await ReadFilterAgainAsync(filterOp, snapshot with { IsStored = result.Succeeded });
            },
            BusySetter(snapshot.Generation, busy => _savingFilter = busy),
            failureMessage);
    }

    private async Task ReadFilterAgainAsync(IConsoleLayerFilterOperation filterOp, FilterWriteSnapshot snapshot)
    {
        var refreshed = await filterOp.GetFilterAsync(LayerId);
        if (snapshot.Generation != _generation) return;
        if (!refreshed.Bound)
        {
            if (!snapshot.IsStored) return;
            var expression = snapshot.Operation == FilterWriteOperation.Clear ? string.Empty : snapshot.Expression;
            refreshed = _filter with { HasFilter = !string.IsNullOrWhiteSpace(expression), Expression = expression, Language = snapshot.Language };
        }

        _filter = refreshed;
        if (snapshot.IsStored && _editFilterExpression == snapshot.Expression) _editFilterExpression = refreshed.Expression;
        if (snapshot.IsStored && _editFilterLanguage == snapshot.Language) _editFilterLanguage = refreshed.Language;
        _filterUnconfirmed = false;
        _baselineFilterExpression = refreshed.Expression;
        _baselineFilterLanguage = refreshed.Language;
        await EmitCountsAsync();
        if (snapshot.IsStored && OnFilterSaved.HasDelegate)
        {
            await OnFilterSaved.InvokeAsync();
        }
    }

    private Task RunGuardedAsync(Func<Task> operation, Action<bool> setBusy, string failureMessage) =>
        Notifications is { } notifications
            ? notifications.RunGuardedAsync(operation, setBusy: setBusy, failureMessage: failureMessage)
            : RunDirectAsync(operation, setBusy);

    private static async Task RunDirectAsync(Func<Task> operation, Action<bool> setBusy)
    {
        setBusy(true);
        try { await operation(); }
        finally { setBusy(false); }
    }

    private async Task EmitCountsAsync()
    {
        var unsaved = TotalUnsavedCount;
        if (unsaved != _lastReportedUnsaved)
        {
            _lastReportedUnsaved = unsaved;
            await UnsavedCountChanged.InvokeAsync(unsaved);
        }

        var pending = TotalPendingCount;
        if (pending != _lastReportedPending)
        {
            _lastReportedPending = pending;
            await PendingCountChanged.InvokeAsync(pending);
        }
    }

    private void EmitCountsSynchronously()
    {
        var unsaved = TotalUnsavedCount;
        if (unsaved != _lastReportedUnsaved)
        {
            _lastReportedUnsaved = unsaved;
            _ = UnsavedCountChanged.InvokeAsync(unsaved);
        }

        var pending = TotalPendingCount;
        if (pending != _lastReportedPending)
        {
            _lastReportedPending = pending;
            _ = PendingCountChanged.InvokeAsync(pending);
        }
    }

    private static string SyncStateClass(ConsoleSyncSchemaResult sync)
    {
        if (sync.Unsupported || (sync.Succeeded && sync.UnpublishedSourceColumns.Count > 0)) return "console-state-warning";
        return sync.Succeeded ? "console-state-success" : "console-state-danger";
    }

    private static bool IsFieldDirty(ConsoleLayerField layerField, FieldEdit edit) =>
        FieldChangeCount(layerField, edit) > 0;

    private static int FieldChangeCount(ConsoleLayerField layerField, FieldEdit edit) =>
        (NormalizeAlias(edit.Alias) != NormalizeAlias(layerField.Alias) ? 1 : 0)
        + (edit.Hidden != layerField.Hidden ? 1 : 0);

    private static string? NormalizeAlias(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value;

    private static string FormatDomainPill(ConsoleLayerField layerField) => layerField.DomainKind switch
    {
        ConsoleDomainKind.CodedValue => $"Coded value ({layerField.CodedValues.Count})",
        ConsoleDomainKind.Range => $"Range ({layerField.RangeMin}–{layerField.RangeMax})",
        _ => "None",
    };

    private static string DomainTooltip(ConsoleLayerField layerField) => layerField.DomainKind switch
    {
        ConsoleDomainKind.CodedValue => $"Edit coded-value domain '{layerField.DomainName ?? layerField.Name}' ({layerField.CodedValues.Count} values)",
        ConsoleDomainKind.Range => $"Edit range domain '{layerField.DomainName ?? layerField.Name}' ({layerField.RangeMin} to {layerField.RangeMax})",
        _ => $"Configure domain or default value for '{layerField.Name}'",
    };

    private static string ChipTooltip(ConsoleLayerField layerField) =>
        string.IsNullOrWhiteSpace(layerField.Alias)
            ? $"Insert {layerField.Name} ({ConsoleLayerFieldTypeFormatter.Format(layerField.Type)})"
            : $"Insert {layerField.Name} — {layerField.Alias} ({ConsoleLayerFieldTypeFormatter.Format(layerField.Type)})";
}
