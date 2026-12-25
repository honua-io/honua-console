using System.Net;
using System.Text;
using System.Text.Json;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.Shell.Tests;

internal sealed class ScriptedConnectionHandler(Guid connectionId, string? credentialReference = null) : HttpMessageHandler
{
    public const string FromSecretReference = "(from secret reference)";

    public List<string> Requests { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.AbsolutePath;
        Requests.Add($"{request.Method.Method} {path}");

        var addressesConnection = path.EndsWith(connectionId.ToString("D"), StringComparison.OrdinalIgnoreCase);
        return Task.FromResult(addressesConnection ? ConnectionResponse(request.Method) : new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    private HttpResponseMessage ConnectionResponse(HttpMethod method)
    {
        if (method == HttpMethod.Delete)
        {
            return JsonOk(new { success = true, message = "Deleted" });
        }

        if (method == HttpMethod.Put)
        {
            return JsonOk(new { success = true, data = MauiConnection("Updated Maui PostGIS", "Require") });
        }

        return method == HttpMethod.Get
            ? JsonOk(new { success = true, data = MauiConnection(description: null, "Prefer") })
            : new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    private object MauiConnection(string? description, string sslMode) => new
    {
        connectionId,
        name = "maui-db",
        description,
        host = credentialReference is null ? "db.internal" : FromSecretReference,
        port = credentialReference is null ? 5432 : 0,
        databaseName = credentialReference is null ? "maui_gis" : FromSecretReference,
        username = credentialReference is null ? "gis" : FromSecretReference,
        provider = "postgis",
        sslRequired = ConsoleSslModes.Encrypts(sslMode),
        sslMode,
        credentialReference,
        isActive = true
    };

    private static HttpResponseMessage JsonOk<T>(T payload) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
    };
}

internal sealed class OverhaulConnectionOperation : IConsoleConnectionCreateOperation
{
    public ConsoleConnectionProviderAvailability Availability { get; set; } = new()
    {
        InstalledProviders = ["postgis", "sqlserver", "mysql", "oracle"]
    };

    public ConsoleConnectionTestOutcome TestOutcome { get; set; } = new() { Tested = true, IsHealthy = true, State = "Healthy" };

    public ConsoleConnectionDetail? Detail { get; set; }

    public ConsoleConnectionCreateResult UpdateResult { get; set; } = new() { Succeeded = true, State = "Updated" };

    public ConsoleConnectionDeleteResult DeleteResult { get; set; } = ConsoleConnectionDeleteResult.Ok("Deleted", "Deleted.");

    public List<string> TestedIds { get; } = [];

    public List<string> DeletedIds { get; } = [];

    public List<(string ConnectionId, ConsoleConnectionUpdateCommand Command)> UpdatedCommands { get; } = [];

    public Task<ConsoleConnectionProviderAvailability> GetProviderAvailabilityAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(Availability);

    public Task<ConsoleConnectionCreateResult> CreateAsync(ConsoleConnectionCreateCommand command, CancellationToken cancellationToken = default) =>
        Task.FromResult(new ConsoleConnectionCreateResult { Succeeded = true, State = "Created", ConnectionId = "new-id", Name = command.Name });

    public Task<ConsoleConnectionTestOutcome> TestAsync(ConsoleConnectionCreateCommand command, CancellationToken cancellationToken = default) =>
        Task.FromResult(TestOutcome);

    public Task<ConsoleConnectionTestOutcome> TestExistingAsync(string connectionId, CancellationToken cancellationToken = default)
    {
        TestedIds.Add(connectionId);
        return Task.FromResult(TestOutcome);
    }

    public Task<ConsoleConnectionDetail?> GetDetailAsync(string connectionId, CancellationToken cancellationToken = default) =>
        Task.FromResult(Detail);

    public Task<ConsoleConnectionCreateResult> UpdateAsync(string connectionId, ConsoleConnectionUpdateCommand command, CancellationToken cancellationToken = default)
    {
        UpdatedCommands.Add((connectionId, command));
        return Task.FromResult(UpdateResult);
    }

    public Task<ConsoleConnectionDeleteResult> DeleteAsync(string connectionId, CancellationToken cancellationToken = default)
    {
        DeletedIds.Add(connectionId);
        return Task.FromResult(DeleteResult);
    }
}

internal sealed class OverhaulPublishOperation : IServiceLayerPublishOperation
{
    public IReadOnlyList<ServiceLayerPublishTable> Tables { get; set; } = [];

    public Task<ServiceLayerPublishResult> PublishAsync(ServiceLayerPublishCommand command, CancellationToken cancellationToken = default) =>
        Task.FromResult(new ServiceLayerPublishResult { Succeeded = true, State = "Published", ServiceName = command.ServiceName, LayerName = command.LayerName, LayerId = 1 });

    public Task<ServiceLayerTableList> ListTablesAsync(string connectionId, CancellationToken cancellationToken = default) =>
        Task.FromResult(new ServiceLayerTableList(Tables));

    public static OverhaulPublishOperation WithTable(string table, string geometryType) => new()
    {
        Tables =
        [
            new ServiceLayerPublishTable
            {
                Schema = "public",
                Table = table,
                GeometryColumn = "geom",
                GeometryType = geometryType,
                Srid = 4326,
                EstimatedRows = 300,
                Columns = ["gid", "name"]
            }
        ]
    };
}

internal sealed class OverhaulOperateDataSource : IOperateTransitionDataSource
{
    public IReadOnlyList<OperateConnectionSummary> Connections { get; set; } = [];

    public IReadOnlyList<OperateServiceDetail> Services { get; set; } = [];

    public static OverhaulOperateDataSource WithConnection(string connectionId) => new()
    {
        Connections = [new OperateConnectionSummary(connectionId, "maui-db", "postgis", "db.local:5432/maui", "postgres", "Healthy", "Now", null)]
    };

    public Task<OperateTransitionWorkspace> GetWorkspaceAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new OperateTransitionWorkspace(Connections, [], Services, [], []));

    public Task<OperateConnectionSummary?> FindConnectionAsync(string connectionId, CancellationToken cancellationToken = default) =>
        Task.FromResult(Connections.FirstOrDefault(c => string.Equals(c.Id, connectionId, StringComparison.OrdinalIgnoreCase)));

    public Task<OperateResourceEditPreview?> FindResourceEditAsync(string resourceId, CancellationToken cancellationToken = default) =>
        Task.FromResult<OperateResourceEditPreview?>(null);

    public Task<OperateServiceDetail?> FindServiceAsync(string serviceName, CancellationToken cancellationToken = default) =>
        Task.FromResult(Services.FirstOrDefault(s => string.Equals(s.Name, serviceName, StringComparison.OrdinalIgnoreCase)));

    public Task<OperateConnectionsView> GetConnectionsViewAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new OperateConnectionsView(Connections, []));

    public Task<OperateResourcesView> GetResourcesViewAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new OperateResourcesView([], []));

    public Task<OperateServicesView> GetServicesViewAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new OperateServicesView(Services, []));

    public Task<OperateServicesView> GetLayersViewAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new OperateServicesView(Services, []));

    public Task<OperateServicesView> GetLayerViewAsync(string resourceId, CancellationToken cancellationToken = default) =>
        Task.FromResult(new OperateServicesView(Services, []));

    public Task<OperateDataView> GetDataViewAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new OperateDataView([], new OperateServicesView(Services, [])));

    public Task<OperateSettingsView> GetSettingsViewAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new OperateSettingsView([], []));
}
