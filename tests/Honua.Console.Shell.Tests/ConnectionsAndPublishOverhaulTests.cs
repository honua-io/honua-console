using System.Net;
using System.Text;
using System.Text.Json;
using Bunit;
using Bunit.TestDoubles;
using Honua.Console.Contracts;
using Honua.Console.Shell.Components.Operate;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Tests;

public sealed class ConnectionsAndPublishOverhaulTests
{
    [Theory]
    [InlineData(SecretReferenceCodec.EnvStore, "PROD_DB_DSN", "env:PROD_DB_DSN", "env")]
    [InlineData(SecretReferenceCodec.AwsStore, "prod-db-creds", "aws:secretsmanager:prod-db-creds", "aws")]
    [InlineData(SecretReferenceCodec.AzureStore, "vault-a:db-secret", "azure:keyvault:vault-a:db-secret", "azure")]
    [InlineData(SecretReferenceCodec.EnvStore, "aws:secretsmanager:already-prefixed", "aws:secretsmanager:already-prefixed", "aws")]
    public void SecretReferenceCodec_BuildsAndExtractsTypeCleanly(
        string store,
        string path,
        string expectedRef,
        string expectedType)
    {
        var built = SecretReferenceCodec.Build(store, path);
        Assert.Equal(expectedRef, built);
        Assert.Equal(expectedType, SecretReferenceCodec.ExtractSecretType(built));
    }

    [Theory]
    [InlineData("Disable", false)]
    [InlineData("Allow", false)]
    [InlineData("Prefer", false)]
    [InlineData("Require", true)]
    [InlineData("VerifyCa", true)]
    [InlineData("VerifyFull", true)]
    public void SslModeCompatibility_MatchesServerEncryptionRule(string sslMode, bool expectedRequired)
    {
        Assert.Equal(expectedRequired, ConsoleConnectionCreateCommand.RequiresEncryptedTransport(sslMode));
    }

    [Fact]
    public async Task ConnectionOperation_DiscoverUpdateDeleteAndGetDetail_WireToServerContracts()
    {
        var connId = Guid.Parse("22222222-0000-4000-8000-000000000001");
        var handler = new ScriptedConnectionHandler(connId);
        using var http = new HttpClient(handler);
        using var client = new HonuaAdminOperateHttpClient(http, new(new Uri("https://server.example")));
        var op = new HonuaServerConsoleConnectionCreateOperation(client);

        var discovered = await op.DiscoverDatabasesAsync(new ConsoleConnectionCreateCommand
        {
            Name = "draft",
            Provider = "postgis",
            Host = "db.internal",
            Port = 5432,
            Username = "gis",
            Password = "secret",
            SslMode = "Prefer"
        });
        Assert.True(discovered.Succeeded);
        Assert.Equal(["maui_gis", "parcels_prod"], discovered.Databases);
        Assert.Contains("POST /api/v1/admin/connections/discover-databases", handler.Requests);

        var detail = await op.GetDetailAsync(connId.ToString("D"));
        Assert.NotNull(detail);
        Assert.Equal("db.internal", detail!.Host);
        Assert.Equal("Prefer", detail.SslMode);

        var updated = await op.UpdateAsync(connId.ToString("D"), new ConsoleConnectionUpdateCommand
        {
            Description = "Updated Maui PostGIS",
            SslMode = "Require",
            SslRequired = true
        });
        Assert.True(updated.Succeeded);
        Assert.Contains($"PUT /api/v1/admin/connections/{connId:D}", handler.Requests);

        var deleted = await op.DeleteAsync(connId.ToString("D"));
        Assert.True(deleted.Succeeded);
        Assert.Contains($"DELETE /api/v1/admin/connections/{connId:D}", handler.Requests);

        // Older server returning 404 on discover-databases falls back gracefully.
        handler.DiscoverStatus = HttpStatusCode.NotFound;
        var unsupported = await op.DiscoverDatabasesAsync(new ConsoleConnectionCreateCommand
        {
            Name = "draft",
            Host = "db.internal",
            Username = "gis",
            Password = "secret"
        });
        Assert.False(unsupported.Succeeded);
        Assert.True(unsupported.Unsupported);
    }

    [Fact]
    public void ConnectionsPage_ShowsSingleAddCtaAndInlineTestManageDeleteActions()
    {
        using var ctx = new BunitContext();
        var connId = "11111111-0000-4000-8000-000000000001";
        var operateData = new FakeOperateDataSource
        {
            Connections =
            [
                new OperateConnectionSummary(connId, "maui-postgis", "postgis", "db.internal:5432/maui", "postgres", "Healthy", "Just now", null)
            ]
        };
        var connOps = new FakeConnectionOperation
        {
            TestOutcome = new ConsoleConnectionTestOutcome { Tested = true, IsHealthy = true, State = "Healthy", Detail = "Opened successfully." },
            DeleteResult = ConsoleConnectionDeleteResult.Ok("Deleted", "Connection deleted.")
        };

        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        ctx.Services.AddSingleton<IOperateTransitionDataSource>(operateData);
        ctx.Services.AddSingleton<IConsoleConnectionCreateOperation>(connOps);

        var page = ctx.Render<OperateConnectionsPage>();

        // Single clean primary CTA (no 5-button toolbar clutter).
        Assert.Single(page.FindAll("[data-add-connection]"));
        Assert.DoesNotContain("Import from a service", page.Markup, StringComparison.Ordinal);

        // Inline Test action.
        page.Find($"[data-connection-row-test='{connId}']").Click();
        Assert.Equal(connId, Assert.Single(connOps.TestedIds));
        Assert.Contains("Opened successfully.", page.Find("[data-connection-action-result]").TextContent, StringComparison.Ordinal);

        // Inline Delete with confirmation.
        page.Find($"[data-connection-row-delete='{connId}']").Click();
        Assert.Empty(connOps.DeletedIds);
        page.Find($"[data-connection-row-delete-confirm='{connId}']").Click();
        Assert.Equal(connId, Assert.Single(connOps.DeletedIds));
    }

    [Fact]
    public void ConnectionNewPage_DefaultsToPreferSsl_BuildsStructuredSecret_AndDiscoversDatabases()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        var connOps = new FakeConnectionOperation
        {
            DiscoveryResult = new ConsoleDatabaseDiscoveryResult
            {
                Succeeded = true,
                State = "Discovered",
                Detail = "Found 2 databases.",
                Databases = ["honua_maui", "postgres"]
            }
        };

        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        ctx.Services.AddSingleton<IOperateTransitionDataSource>(new FakeOperateDataSource());
        ctx.Services.AddSingleton<IConsoleConnectionCreateOperation>(connOps);

        var page = ctx.Render<OperateConnectionNewPage>();

        // Provider chooser cards include PostGIS, SQL Server, MySQL, Oracle, and Amazon S3.
        Assert.NotNull(page.Find("[data-provider-card='postgis']"));
        Assert.NotNull(page.Find("[data-provider-card='sqlserver']"));
        Assert.NotNull(page.Find("[data-provider-card='mysql']"));
        Assert.NotNull(page.Find("[data-provider-card='oracle']"));
        Assert.NotNull(page.Find("[data-provider-card='aws-s3']"));

        // Default SSL mode is Prefer.
        Assert.Equal("Prefer", page.Find("[data-ssl-mode]").GetAttribute("value"));

        // Fill host/user/password and discover databases.
        page.Find("input[placeholder='db-prod.honua.internal']").Input("db.maui.local");
        page.Find("input[placeholder='honua_reader']").Input("postgres");
        page.Find("input[type='password']").Input("secret-pass");
        page.Find("[data-discover-databases]").Click();

        var dbSelect = page.Find("[data-discovered-databases]");
        Assert.Contains("honua_maui", dbSelect.InnerHtml, StringComparison.Ordinal);
        Assert.Contains("postgres", dbSelect.InnerHtml, StringComparison.Ordinal);

        // Structured Secret Store picker builds aws:secretsmanager:... underneath.
        page.Find("[data-credential-source]").Change("secret");
        page.Find("[data-secret-store]").Change(SecretReferenceCodec.AwsStore);
        page.Find("[data-secret-reference]").Input("prod-db-creds");
        Assert.Equal("aws:secretsmanager:prod-db-creds", page.Find("[data-secret-preview]").TextContent);
        Assert.Equal("aws", page.Find("[data-secret-type]").TextContent);
    }

    [Fact]
    public void ConnectionDetailPage_SupportsEditDeleteAndBrowseTablesWithPublishLink()
    {
        using var ctx = new BunitContext();
        var connId = "33333333-0000-4000-8000-000000000003";
        var operateData = new FakeOperateDataSource
        {
            Connections =
            [
                new OperateConnectionSummary(connId, "maui-db", "postgis", "db.local:5432/maui", "postgres", "Healthy", "Now", null)
            ]
        };
        var connOps = new FakeConnectionOperation
        {
            Detail = new ConsoleConnectionDetail
            {
                ConnectionId = connId,
                Name = "maui-db",
                Host = "db.local",
                Port = 5432,
                DatabaseName = "maui",
                Username = "postgres",
                Provider = "postgis",
                SslMode = "Prefer",
                Description = "Maui GIS"
            },
            UpdateResult = new ConsoleConnectionCreateResult { Succeeded = true, State = "Updated", Detail = "Connection settings saved." },
            DeleteResult = ConsoleConnectionDeleteResult.Ok("Deleted", "Connection deleted.")
        };
        var publishOp = new FakePublishOperation
        {
            Tables =
            [
                new ServiceLayerPublishTable
                {
                    Schema = "public",
                    Table = "parcels",
                    GeometryColumn = "geom",
                    GeometryType = "MultiPolygon",
                    Srid = 4326,
                    EstimatedRows = 4200,
                    Columns = ["gid", "tmk"]
                }
            ]
        };

        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        ctx.Services.AddSingleton<IOperateTransitionDataSource>(operateData);
        ctx.Services.AddSingleton<IConsoleConnectionCreateOperation>(connOps);
        ctx.Services.AddSingleton<IServiceLayerPublishOperation>(publishOp);

        var page = ctx.Render<OperateConnectionDetailPage>(p => p.Add(x => x.ConnectionId, connId));

        // Browse tables panel with 1-click Publish layer link.
        var publishLink = page.Find("[data-table-publish-link='public.parcels']");
        var href = publishLink.GetAttribute("href") ?? string.Empty;
        Assert.Contains($"/operate/publishing/quick?connectionId={connId}&schema=public&table=parcels", href, StringComparison.Ordinal);

        // Edit connection saves via UpdateAsync.
        page.Find("[data-connection-edit-toggle]").Click();
        page.Find("[data-edit-description]").Change("Updated Maui GIS");
        page.Find("[data-connection-edit-save]").Click();
        var saved = Assert.Single(connOps.UpdatedCommands);
        Assert.Equal("Updated Maui GIS", saved.Command.Description);

        // Delete with confirm navigates back to /operate/connections.
        page.Find("[data-connection-delete-toggle]").Click();
        page.Find("[data-connection-delete-accept]").Click();
        Assert.Equal(connId, Assert.Single(connOps.DeletedIds));
        Assert.EndsWith("/operate/connections", ctx.Services.GetRequiredService<BunitNavigationManager>().Uri, StringComparison.Ordinal);
    }

    [Fact]
    public void AddDataHub_RendersThreeCleanCardsWithoutDeadStyleStep()
    {
        using var ctx = new BunitContext();
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        ctx.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        ctx.Services.AddSingleton<IConsoleFileImportOperation>(new FakeFileImportOperation());
        ctx.Services.AddSingleton<IOperateTransitionDataSource>(new FakeOperateDataSource());

        var cut = ctx.Render<DataToPublishFlow>();

        Assert.NotNull(cut.Find("[data-add-data-card='table']"));
        Assert.NotNull(cut.Find("[data-add-data-card='file']"));
        Assert.NotNull(cut.Find("[data-add-data-card='remote']"));
        Assert.DoesNotContain("Go live does not apply the style", cut.Markup, StringComparison.Ordinal);
        Assert.Empty(cut.FindAll("[data-step-rail]"));
    }

    [Fact]
    public void PublishLayerPage_ProvidesExistingServiceDropdownRemovesSaveDraftAndPreselectsConnectionTable()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        var connId = "44444444-0000-4000-8000-000000000004";
        var operateData = new FakeOperateDataSource
        {
            Connections =
            [
                new OperateConnectionSummary(connId, "maui-db", "postgis", "db.local:5432/maui", "postgres", "Healthy", "Now", null)
            ],
            Services =
            [
                new OperateServiceDetail("maui_gis", "Maui GIS", "FeatureServer", "Running", "Honua", [], [], [])
            ]
        };
        var publishOp = new FakePublishOperation
        {
            Tables =
            [
                new ServiceLayerPublishTable
                {
                    Schema = "public",
                    Table = "roads",
                    GeometryColumn = "geom",
                    GeometryType = "LineString",
                    Srid = 4326,
                    EstimatedRows = 300,
                    Columns = ["gid", "name"]
                }
            ]
        };

        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        ctx.Services.AddSingleton<IConsoleNotificationService, ConsoleNotificationService>();
        ctx.Services.AddSingleton<IOperateTransitionDataSource>(operateData);
        ctx.Services.AddSingleton<IServiceLayerPublishOperation>(publishOp);

        ctx.Services.GetRequiredService<BunitNavigationManager>()
            .NavigateTo($"operate/publishing/quick?connectionId={connId}&schema=public&table=roads");

        var page = ctx.Render<OperatePublishLayerPage>();

        // Dead Save draft button and internal jargon removed.
        Assert.Empty(page.FindAll("[data-workspace-save]"));
        Assert.DoesNotContain("The logical Service identity stays the same", page.Markup, StringComparison.Ordinal);

        // Existing service dropdown populated + Create new service option.
        var serviceSelect = page.Find("[data-publish-service-select]");
        Assert.Contains("Create new service", serviceSelect.InnerHtml, StringComparison.Ordinal);
        Assert.Contains("Maui GIS", serviceSelect.InnerHtml, StringComparison.Ordinal);

        // Pre-selected connection & table from query string.
        Assert.Equal(connId, page.Find("[data-workspace-field='connectionId']").GetAttribute("value"));
        Assert.Equal("public.roads", page.Find("[data-workspace-field='table']").GetAttribute("value"));
    }

    [Fact]
    public void ExportNewPage_DirectVisitWithCatalog_ShowsServiceAndLayerDropdownsAndStartsExport()
    {
        using var ctx = new BunitContext();
        var exportsClient = new StubExportsClient
        {
            Create = OperateSectionResult<ExportResponse>.Allowed(
                new ExportResponse { Id = "maui-parcels", Status = "running" },
                message: "Export started.")
        };
        var operateData = new FakeOperateDataSource
        {
            Services =
            [
                new OperateServiceDetail(
                    "maui_gis",
                    "Maui GIS",
                    "FeatureServer",
                    "Running",
                    "Honua",
                    [
                        new OperateServiceLayer(5, "Parcels", "MultiPolygon", "res-5", "parcels"),
                        new OperateServiceLayer(6, "Roads", "LineString", "res-6", "roads")
                    ],
                    [],
                    [])
            ]
        };

        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        ctx.Services.AddSingleton<IConsoleExportsClient>(exportsClient);
        ctx.Services.AddSingleton<IOperateTransitionDataSource>(operateData);
        ctx.Services.GetRequiredService<BunitNavigationManager>().NavigateTo("operate/exports/new");

        var page = ctx.Render<OperateExportNewPage>();

        Assert.NotNull(page.Find("[data-export-service-select]"));
        Assert.NotNull(page.Find("[data-export-layer-select]"));
        page.Find("[data-export-layer-select]").Change("6");
        page.Find("[data-export-create]").Click();

        var request = Assert.Single(exportsClient.CreateCalls);
        Assert.Equal("maui_gis", request.Source.ServiceId);
        Assert.Equal(6, request.Source.LayerId);
        Assert.Equal("Roads", request.Source.Name);
        Assert.NotNull(page.Find("[data-export-started]"));
    }

    private sealed class ScriptedConnectionHandler(Guid connId) : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];
        public HttpStatusCode DiscoverStatus { get; set; } = HttpStatusCode.OK;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            Requests.Add($"{request.Method.Method} {path}");

            if (path.EndsWith("/discover-databases", StringComparison.Ordinal))
            {
                if (DiscoverStatus != HttpStatusCode.OK)
                {
                    return Task.FromResult(new HttpResponseMessage(DiscoverStatus));
                }

                return Task.FromResult(JsonOk(new { success = true, data = new { databases = new[] { "parcels_prod", "maui_gis" }, provider = "postgis" } }));
            }

            if (request.Method == HttpMethod.Get && path.EndsWith(connId.ToString("D"), StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(JsonOk(new
                {
                    success = true,
                    data = new
                    {
                        connectionId = connId,
                        name = "maui-db",
                        host = "db.internal",
                        port = 5432,
                        databaseName = "maui_gis",
                        username = "gis",
                        provider = "postgis",
                        sslRequired = false,
                        sslMode = "Prefer",
                        isActive = true
                    }
                }));
            }

            if (request.Method == HttpMethod.Put && path.EndsWith(connId.ToString("D"), StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(JsonOk(new
                {
                    success = true,
                    data = new
                    {
                        connectionId = connId,
                        name = "maui-db",
                        description = "Updated Maui PostGIS",
                        host = "db.internal",
                        port = 5432,
                        databaseName = "maui_gis",
                        provider = "postgis",
                        sslRequired = true,
                        sslMode = "Require",
                        isActive = true
                    }
                }));
            }

            if (request.Method == HttpMethod.Delete && path.EndsWith(connId.ToString("D"), StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(JsonOk(new { success = true, message = "Deleted" }));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage JsonOk<T>(T payload) => new(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };
    }

    private sealed class FakeConnectionOperation : IConsoleConnectionCreateOperation
    {
        public ConsoleConnectionProviderAvailability Availability { get; set; } = new()
        {
            InstalledProviders = ["postgis", "sqlserver", "mysql", "oracle"]
        };

        public ConsoleConnectionTestOutcome TestOutcome { get; set; } = new() { Tested = true, IsHealthy = true, State = "Healthy" };
        public ConsoleConnectionDetail? Detail { get; set; }
        public ConsoleConnectionCreateResult UpdateResult { get; set; } = new() { Succeeded = true, State = "Updated" };
        public ConsoleConnectionDeleteResult DeleteResult { get; set; } = ConsoleConnectionDeleteResult.Ok("Deleted", "Deleted.");
        public ConsoleDatabaseDiscoveryResult DiscoveryResult { get; set; } = ConsoleDatabaseDiscoveryResult.NotSupported("Unsupported.");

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

        public Task<ConsoleDatabaseDiscoveryResult> DiscoverDatabasesAsync(ConsoleConnectionCreateCommand command, CancellationToken cancellationToken = default) =>
            Task.FromResult(DiscoveryResult);
    }

    private sealed class FakePublishOperation : IServiceLayerPublishOperation
    {
        public IReadOnlyList<ServiceLayerPublishTable> Tables { get; set; } = [];

        public Task<ServiceLayerPublishResult> PublishAsync(ServiceLayerPublishCommand command, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ServiceLayerPublishResult { Succeeded = true, State = "Published", ServiceName = command.ServiceName, LayerName = command.LayerName, LayerId = 1 });

        public Task<IReadOnlyList<ServiceLayerPublishTable>> ListTablesAsync(string connectionId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Tables);
    }

    private sealed class FakeFileImportOperation : IConsoleFileImportOperation
    {
        public Task<IReadOnlyList<string>> GetSupportedExtensionsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>([".gpkg", ".geojson", ".zip"]);

        public Task<ConsoleFileImportPreview> PreviewAsync(byte[] bytes, string fileName, CancellationToken cancellationToken = default, string? sourceLayer = null) =>
            Task.FromResult(new ConsoleFileImportPreview { Succeeded = false, State = "Unsupported" });

        public Task<OperateSectionResult<HonuaAdminCoordinateSystemSearch>> SearchCoordinateSystemsAsync(
            string query, string authorityBinding, CancellationToken cancellationToken = default) =>
            Task.FromResult(OperateSectionResult<HonuaAdminCoordinateSystemSearch>.Denied(OperateSectionStatus.Unavailable, "Unavailable"));

        public Task<ConsoleFileImportResult> ImportAsync(ConsoleFileImportCommand command, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ConsoleFileImportResult { Succeeded = false, State = "Unsupported" });
    }

    private sealed class FakeOperateDataSource : IOperateTransitionDataSource
    {
        public IReadOnlyList<OperateConnectionSummary> Connections { get; set; } = [];
        public IReadOnlyList<OperateServiceDetail> Services { get; set; } = [];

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
}
