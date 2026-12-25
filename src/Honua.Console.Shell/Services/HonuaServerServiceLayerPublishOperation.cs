using Honua.Sdk.Admin.Models;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

public sealed class HonuaServerServiceLayerPublishOperation : IServiceLayerPublishOperation
{
    // The server refuses a large table with this code before it starts. Every other server error can follow the commit.
    private const string NoJobRunner = "durable-runner-required";

    private readonly IHonuaAdminOperateClient _client;
    private readonly IConsoleAuthorityBindingValidator? _authority;

    public HonuaServerServiceLayerPublishOperation(IHonuaAdminOperateClient client, IConsoleAuthorityBindingValidator? authority = null)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _authority = authority;
    }

    public async Task<ServiceLayerPublishResult> PublishAsync(
        ServiceLayerPublishCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (command.FolderId.IsSpecified && string.IsNullOrWhiteSpace(command.AuthorityBinding))
            return new() { State = "Target unverified", Detail = "Refresh Folders and review the publishing target before choosing a Folder or Root." };

        if (command.AuthorityBinding is { } reviewedBinding &&
            (_authority is null || !await _authority.IsCurrentAsync(reviewedBinding, cancellationToken)))
            return new() { State = "Target changed", Detail = "Your user or environment changed. Review the original publishing target." };

        var request = ToRequest(command);
        var result = await ConsoleBoundWrite.SendAsync(
            () => command.AuthorityBinding is { } binding
                ? _client.PublishLayerBoundAsync(command.ConnectionId, request, binding, cancellationToken)
                : _client.PublishLayerAsync(command.ConnectionId, request, cancellationToken),
            command.AuthorityBinding is { } sentBinding && _authority is { } bindingValidator
                ? () => bindingValidator.IsCurrentAsync(sentBinding, CancellationToken.None) : null).ConfigureAwait(false);
        if (result.Issue is { State: ConsoleWriteOutcome.UnverifiedState } unverified)
            return new() { State = unverified.State, Detail = unverified.Detail };
        if (result.Data?.Layer is { } layer)
            return Published(layer, command.ServiceName);
        if (result.Data?.Queued is { } queued)
        {
            return ServiceLayerPublishProgress.Queued(
                new ServiceLayerPublishJob(command.ConnectionId, queued.JobId, command.ServiceName), queued.RowsTotal) with
            {
                LayerName = command.LayerName
            };
        }
        return result.Issue is { LeavesChangeOpen: true } open && open.Receipt?.Code != NoJobRunner
            ? new() { State = ConsoleWriteOutcome.UnverifiedState, Detail = $"{ConsoleWriteOutcome.UnverifiedDetail} {open.Detail}" }
            : Rejected(result.Issue);
    }

    private static PublishLayerRequest ToRequest(ServiceLayerPublishCommand command) => new()
    {
        FolderId = command.FolderId,
        PublicName = command.PublicName,
        Schema = command.Schema,
        Table = command.Table,
        LayerName = command.LayerName,
        Description = command.Description,
        GeometryColumn = command.GeometryColumn,
        GeometryType = command.GeometryType,
        Srid = command.Srid,
        PrimaryKey = command.PrimaryKey,
        Fields = command.Fields,
        ServiceName = command.ServiceName,
        Enabled = command.Enabled
    };

    private static ServiceLayerPublishResult Published(HonuaAdminPublishedLayerSummary layer, string requestedService) => new()
    {
        Succeeded = true,
        State = layer.Enabled == false ? "Disabled" : "Published",
        Detail = "The layer is live on honua-server and queryable through its FeatureServer endpoint.",
        LayerId = layer.LayerId,
        ServiceLayerIndex = ServiceLayerIndex.From(layer.ServiceLayerIndex),
        LayerName = layer.LayerName,
        ServiceName = layer.ServiceName ?? requestedService,
        GeometryType = layer.GeometryType,
        Srid = layer.Srid,
        Enabled = layer.Enabled
    };

    private static ServiceLayerPublishResult Rejected(HonuaAdminEndpointIssue? issue) => new()
    {
        Succeeded = false,
        State = issue?.State ?? "Unavailable",
        Detail = issue?.Detail ?? "The Honua server did not accept the layer-publish request.",
        FieldErrors = (issue?.FieldErrors ?? [])
            .Where(error => error.Message.Length > 0)
            .Select(error => new ServiceLayerPublishFieldError(error.Code, error.Message, error.Path, error.FieldId, error.Severity))
            .ToArray()
    };

    public async Task<ServiceLayerPublishResult> ReadPublishJobAsync(
        ServiceLayerPublishJob job,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(job);
        var result = await _client.GetLayerPublishJobAsync(job.ConnectionId, job.JobId, cancellationToken).ConfigureAwait(false);
        return ServiceLayerPublishProgress.From(job, result);
    }

    public async Task<ServiceLayerTableList> ListTablesAsync(
        string connectionId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionId);

        var result = await _client.ListConnectionTablesAsync(connectionId, cancellationToken).ConfigureAwait(false);
        if (result.Data is not { } discovery)
        {
            // A failed read is not an empty connection: report it so the picker can offer a retry.
            if (result.Issue is { } issue)
            {
                throw new ServiceLayerTableReadException(OperateCapabilityState.FromIssue("Connections", issue));
            }

            return ServiceLayerTableList.Empty;
        }

        return new(MapTables(discovery.Tables ?? []))
        {
            UnlistedSchemas = discovery.HiddenSchemas ?? [],
            UnlistedSchemasReason = discovery.HiddenSchemasReason
        };
    }

    private static ServiceLayerPublishTable[] MapTables(IReadOnlyList<HonuaAdminTableInfo> tables) =>
        tables
            .Where(table => !string.IsNullOrWhiteSpace(table.Table))
            .Select(table => new ServiceLayerPublishTable
            {
                Schema = table.Schema ?? "public",
                Table = table.Table!,
                GeometryColumn = table.GeometryColumn,
                GeometryType = table.GeometryType,
                Srid = table.Srid,
                EstimatedRows = table.EstimatedRows,
                Columns = (table.Columns ?? [])
                    .Select(column => column.Name)
                    .Where(name => !string.IsNullOrWhiteSpace(name))
                    .Select(name => name!)
                    .ToArray()
            })
            .ToArray();
}
