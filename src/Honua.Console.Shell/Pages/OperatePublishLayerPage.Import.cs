using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Honua.Sdk.Admin.Models;
using Microsoft.AspNetCore.Components;

namespace Honua.Console.Shell.Pages;

public partial class OperatePublishLayerPage
{
    [SupplyParameterFromQuery(Name = "connectionId")]
    public string? InitialConnectionId { get; set; }

    [SupplyParameterFromQuery(Name = "schema")]
    public string? ImportedSchema { get; set; }

    [SupplyParameterFromQuery(Name = "table")]
    public string? ImportedTable { get; set; }

    [SupplyParameterFromQuery(Name = "folder")]
    public string? InitialFolderId { get; set; }

    private (string? ConnectionId, string? Schema, string? Table) _importSelection;
    private string? _appliedInitialFolderId;
    private string? _unconfirmedFolderId;
    private bool _importSelectionApplied;
    private string? _importSelectionNotice;
    private int _connectionChoiceVersion;

    private (string? ConnectionId, string? Schema, string? Table) QueryImportSelection =>
        (InitialConnectionId, ImportedSchema, ImportedTable);

    // Recorded before the connection load yields, so a query change during that load is still seen as a change.
    protected override void OnInitialized()
    {
        _importSelection = QueryImportSelection;
        _serviceRequest = RequestedService;
    }

    protected override Task OnParametersSetAsync()
    {
        ApplyInitialFolderId();
        ApplyServiceRequestChange();
        var selection = QueryImportSelection;
        if (_importSelectionApplied && _importSelection == selection) return Task.CompletedTask;
        var queryChanged = _importSelection != selection;
        _importSelection = selection;
        _importSelectionApplied = true;
        if (queryChanged) ResetConnectionChoice();
        if (!string.IsNullOrEmpty(_connectionId)) return Task.CompletedTask;
        _importSelectionNotice = string.IsNullOrWhiteSpace(selection.Schema) || string.IsNullOrWhiteSpace(selection.Table)
            ? null
            : string.IsNullOrWhiteSpace(selection.ConnectionId)
                ? $"Choose the connection containing {selection.Schema}.{selection.Table}."
                : null;
        return ApplyInitialConnectionSelectionAsync();
    }

    private void ApplyInitialFolderId()
    {
        var requested = string.IsNullOrWhiteSpace(InitialFolderId) ? null : InitialFolderId.Trim();
        if (requested is null || string.Equals(requested, _appliedInitialFolderId, StringComparison.Ordinal))
        {
            return;
        }

        _appliedInitialFolderId = requested;
        _folderId = new OptionalString(requested);
        _folderAuthority = null;
        _unconfirmedFolderId = requested;
    }

    private void KeepFolderAuthority(string? binding)
    {
        _folderAuthority = binding;
        _unconfirmedFolderId = null;
    }

    private void ResetConnectionChoice()
    {
        _connectionChoiceVersion++;
        _connectionId = string.Empty;
        ClearTableChoice();
        _tableLoad.Reset();
    }

    private async Task ApplyInitialConnectionSelectionAsync()
    {
        if (_connections.Count == 0 || !string.IsNullOrEmpty(_connectionId))
        {
            return;
        }

        var match = string.IsNullOrWhiteSpace(InitialConnectionId)
            ? OnlyConnectionForImportedTable()
            : _connections.FirstOrDefault(connection =>
                string.Equals(connection.Id, InitialConnectionId, StringComparison.OrdinalIgnoreCase));
        if (match is null)
        {
            return;
        }

        _connectionId = match.Id;
        await OnConnectionChanged();
    }

    // An imported table without a named connection is on the server's own database; with one connection that is the only choice.
    private OperateConnectionSummary? OnlyConnectionForImportedTable() =>
        !string.IsNullOrWhiteSpace(ImportedSchema) && !string.IsNullOrWhiteSpace(ImportedTable) && _connections.Count == 1
            ? _connections[0]
            : null;

    private void SelectImportedTable()
    {
        var table = _tableLoad.Tables.FirstOrDefault(table =>
            string.Equals(table.Schema, ImportedSchema, StringComparison.OrdinalIgnoreCase)
            && string.Equals(table.Table, ImportedTable, StringComparison.OrdinalIgnoreCase));
        if (table is null) return;
        _tableKey = table.QualifiedName;
        OnTableChanged();
    }
}
