using Honua.Console.Shell.Services;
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

    private (string? ConnectionId, string? Schema, string? Table)? _importSelection;
    private string? _importSelectionNotice;
    private int _connectionChoiceVersion;

    protected override Task OnParametersSetAsync()
    {
        var selection = (ConnectionId: InitialConnectionId, Schema: ImportedSchema, Table: ImportedTable);
        if (_importSelection == selection) return Task.CompletedTask;
        _importSelection = selection;
        _connectionChoiceVersion++;
        _connectionId = string.Empty;
        ClearTableChoice();
        _tableLoad.Reset();
        _importSelectionNotice = string.IsNullOrWhiteSpace(selection.Schema) || string.IsNullOrWhiteSpace(selection.Table)
            ? null
            : string.IsNullOrWhiteSpace(selection.ConnectionId)
                ? $"Choose the connection containing {selection.Schema}.{selection.Table}."
                : null;
        return ApplyInitialConnectionSelectionAsync();
    }

    private async Task ApplyInitialConnectionSelectionAsync()
    {
        if (string.IsNullOrWhiteSpace(InitialConnectionId) || _connections.Count == 0)
        {
            return;
        }

        var match = _connections.FirstOrDefault(connection =>
            string.Equals(connection.Id, InitialConnectionId, StringComparison.OrdinalIgnoreCase));
        if (match is null || string.Equals(_connectionId, match.Id, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _connectionId = match.Id;
        await OnConnectionChanged();
    }

    private void SelectImportedTable()
    {
        var table = _tableLoad.Tables.FirstOrDefault(table =>
            string.Equals(table.Schema, ImportedSchema, StringComparison.OrdinalIgnoreCase)
            && string.Equals(table.Table, ImportedTable, StringComparison.OrdinalIgnoreCase));
        if (table is null) return;
        _tableKey = table.QualifiedName;
        OnTableChanged();
        if (string.IsNullOrWhiteSpace(_serviceName) && string.Equals(_serviceSelection, NewServiceSentinel, StringComparison.Ordinal))
        {
            _serviceName = table.Table;
        }
    }
}
