using Bunit;
using Bunit.TestDoubles;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Tests;

public sealed class ConnectionsOverhaulTests
{
    private static readonly Guid MauiConnectionId = Guid.Parse("22222222-0000-4000-8000-000000000001");

    [Theory]
    [InlineData(SecretReferenceCodec.EnvStore, "PROD_DB_DSN", "env:PROD_DB_DSN")]
    [InlineData(SecretReferenceCodec.AwsStore, "prod-db-creds", "aws:secretsmanager:prod-db-creds")]
    [InlineData(SecretReferenceCodec.AzureStore, "vault-a:db-secret", "azure:keyvault:vault-a:db-secret")]
    [InlineData(SecretReferenceCodec.EnvStore, "aws:secretsmanager:already-prefixed", "aws:secretsmanager:already-prefixed")]
    public void SecretReferenceCodec_BuildsTheStorePrefixedReference(string store, string path, string expectedReference)
    {
        Assert.Equal(expectedReference, SecretReferenceCodec.Build(store, path));
    }

    [Theory]
    [InlineData("env:PROD_DB_DSN", "env")]
    [InlineData("aws:secretsmanager:prod-db-creds", "aws")]
    [InlineData("azure:keyvault:vault-a:db-secret", "azure")]
    public void SecretReferenceCodec_ExtractsTheSecretTypeFromTheReference(string reference, string expectedType)
    {
        Assert.Equal(expectedType, SecretReferenceCodec.ExtractSecretType(reference));
    }

    [Theory]
    [InlineData("Require")]
    [InlineData("VerifyCa")]
    [InlineData("VerifyFull")]
    public void EncryptingSslModes_SatisfySslRequired(string sslMode)
    {
        Assert.True(ConsoleSslModes.Encrypts(sslMode));
    }

    [Theory]
    [InlineData("Disable")]
    [InlineData("Allow")]
    [InlineData("Prefer")]
    public void NonEncryptingSslModes_DoNotSatisfySslRequired(string sslMode)
    {
        Assert.False(ConsoleSslModes.Encrypts(sslMode));
    }

    [Fact]
    public async Task ConnectionOperation_ReadsDetailFromServerContracts()
    {
        var handler = new ScriptedConnectionHandler(MauiConnectionId);
        using var client = CreateClient(handler);
        var operation = new HonuaServerConsoleConnectionCreateOperation(client);

        var detail = await operation.GetDetailAsync(MauiConnectionId.ToString("D"));
        Assert.NotNull(detail);
        Assert.Equal("db.internal", detail!.Host);
        Assert.Equal("Prefer", detail.SslMode);
    }

    [Fact]
    public async Task ConnectionOperation_UpdatesAndDeletes()
    {
        var handler = new ScriptedConnectionHandler(MauiConnectionId);
        using var client = CreateClient(handler);
        var operation = new HonuaServerConsoleConnectionCreateOperation(client);

        var updated = await operation.UpdateAsync(MauiConnectionId.ToString("D"), new ConsoleConnectionUpdateCommand
        {
            Description = "Updated Maui PostGIS",
            SslMode = "Require",
            SslRequired = true
        });
        Assert.True(updated.Succeeded);
        Assert.Contains($"PUT /api/v1/admin/connections/{MauiConnectionId:D}", handler.Requests);

        var deleted = await operation.DeleteAsync(MauiConnectionId.ToString("D"));
        Assert.True(deleted.Succeeded);
        Assert.Contains($"DELETE /api/v1/admin/connections/{MauiConnectionId:D}", handler.Requests);
    }

    [Fact]
    public async Task ConnectionOperation_RefusesAPasswordThatWouldReplaceASecretReference()
    {
        var handler = new ScriptedConnectionHandler(MauiConnectionId, credentialReference: "env:MAUI_DB");
        using var client = CreateClient(handler);
        var operation = new HonuaServerConsoleConnectionCreateOperation(client);

        var refused = await operation.UpdateAsync(MauiConnectionId.ToString("D"), new ConsoleConnectionUpdateCommand
        {
            Host = "new-db.internal",
            Password = "typed-password"
        });

        Assert.False(refused.Succeeded);
        Assert.Contains("secret reference", refused.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain(handler.Requests, request => request.StartsWith("PUT", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("new-db.internal", null)]
    [InlineData(null, 6432)]
    public async Task ConnectionOperation_SaysTheSecretMustChangeWithAMovedEndpoint(string? host, int? port)
    {
        var detail = await SavedDetailForSecretReferenceConnection(host, port);

        Assert.Contains("in the secret too", detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ConnectionOperation_LeavesTheSecretOutWhenTheEndpointStays()
    {
        var detail = await SavedDetailForSecretReferenceConnection(ScriptedConnectionHandler.FromSecretReference, null);

        Assert.Equal("Connection settings saved.", detail);
    }

    private static async Task<string?> SavedDetailForSecretReferenceConnection(string? host, int? port)
    {
        using var client = CreateClient(new ScriptedConnectionHandler(MauiConnectionId, credentialReference: "env:MAUI_DB"));

        var updated = await new HonuaServerConsoleConnectionCreateOperation(client).UpdateAsync(
            MauiConnectionId.ToString("D"),
            new ConsoleConnectionUpdateCommand { Host = host, Port = port });

        Assert.True(updated.Succeeded);
        return updated.Detail;
    }

    [Fact]
    public async Task ConnectionOperation_SendsAPasswordForAManagedConnection()
    {
        var handler = new ScriptedConnectionHandler(MauiConnectionId);
        using var client = CreateClient(handler);
        var operation = new HonuaServerConsoleConnectionCreateOperation(client);

        var updated = await operation.UpdateAsync(
            MauiConnectionId.ToString("D"),
            new ConsoleConnectionUpdateCommand { Host = "new-db.internal", Password = "typed-password" });

        Assert.True(updated.Succeeded);
        Assert.Equal("Connection settings saved.", updated.Detail);
    }

    [Fact]
    public void ConnectionsPage_ShowsSingleAddCtaAndInlineTestManageDeleteActions()
    {
        using var ctx = new BunitContext();
        var connectionId = "11111111-0000-4000-8000-000000000001";
        var connections = new OverhaulConnectionOperation
        {
            TestOutcome = new ConsoleConnectionTestOutcome { Tested = true, IsHealthy = true, State = "Healthy", Detail = "Opened successfully." },
            DeleteResult = ConsoleConnectionDeleteResult.Ok("Deleted", "Connection deleted.")
        };
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        ctx.Services.AddSingleton<IOperateTransitionDataSource>(OverhaulOperateDataSource.WithConnection(connectionId));
        ctx.Services.AddSingleton<IConsoleConnectionCreateOperation>(connections);

        var page = ctx.Render<OperateConnectionsPage>();

        Assert.Single(page.FindAll("[data-add-connection]"));
        Assert.DoesNotContain("Import from a service", page.Markup, StringComparison.Ordinal);

        page.Find($"[data-connection-row-test='{connectionId}']").Click();
        Assert.Equal(connectionId, Assert.Single(connections.TestedIds));
        Assert.Contains("Opened successfully.", page.Find("[data-connection-action-result]").TextContent, StringComparison.Ordinal);

        page.Find($"[data-connection-row-delete='{connectionId}']").Click();
        Assert.Empty(connections.DeletedIds);
        page.Find($"[data-connection-row-delete-confirm='{connectionId}']").Click();
        Assert.Equal(connectionId, Assert.Single(connections.DeletedIds));
    }

    [Fact]
    public void ConnectionNewPage_OffersEveryProviderAndDefaultsToRequiredSsl()
    {
        using var ctx = new BunitContext();
        var page = RenderNewConnectionPage(ctx, new OverhaulConnectionOperation());

        foreach (var provider in new[] { "postgis", "sqlserver", "mysql", "oracle", "aws-s3" })
        {
            Assert.NotNull(page.Find($"[data-provider-card='{provider}']"));
        }

        Assert.Equal("Require", page.Find("[data-ssl-mode]").GetAttribute("value"));
    }

    [Fact]
    public void ConnectionNewPage_TakesTheDatabaseNameAndBuildsAStructuredSecretReference()
    {
        using var ctx = new BunitContext();
        var page = RenderNewConnectionPage(ctx, new OverhaulConnectionOperation());

        Assert.Empty(page.FindAll("[data-discover-databases],[data-discovered-databases]"));
        Assert.DoesNotContain("Discover Databases", page.Markup, StringComparison.Ordinal);
        page.Find("[data-database-input]").Input("honua_maui");
        Assert.Equal("honua_maui", page.Find("[data-database-input]").GetAttribute("value"));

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
        var connectionId = "33333333-0000-4000-8000-000000000003";
        var connections = new OverhaulConnectionOperation
        {
            Detail = MauiDetail(connectionId),
            UpdateResult = new ConsoleConnectionCreateResult { Succeeded = true, State = "Updated", Detail = "Connection settings saved." },
            DeleteResult = ConsoleConnectionDeleteResult.Ok("Deleted", "Connection deleted.")
        };
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        ctx.Services.AddSingleton<IOperateTransitionDataSource>(OverhaulOperateDataSource.WithConnection(connectionId));
        ctx.Services.AddSingleton<IConsoleConnectionCreateOperation>(connections);
        ctx.Services.AddSingleton<IServiceLayerPublishOperation>(OverhaulPublishOperation.WithTable("parcels", "MultiPolygon"));

        var page = ctx.Render<OperateConnectionDetailPage>(p => p.Add(x => x.ConnectionId, connectionId));

        var publishHref = page.Find("[data-table-publish-link='public.parcels']").GetAttribute("href") ?? string.Empty;
        Assert.Contains($"/operate/publishing/quick?connectionId={connectionId}&schema=public&table=parcels", publishHref, StringComparison.Ordinal);

        page.Find("[data-connection-edit-toggle]").Click();
        page.Find("[data-edit-description]").Change("Updated Maui GIS");
        page.Find("[data-connection-edit-save]").Click();
        Assert.Equal("Updated Maui GIS", Assert.Single(connections.UpdatedCommands).Command.Description);

        page.Find("[data-connection-delete-toggle]").Click();
        page.Find("[data-connection-delete-accept]").Click();
        Assert.Equal(connectionId, Assert.Single(connections.DeletedIds));
        Assert.EndsWith("/operate/connections", ctx.Services.GetRequiredService<BunitNavigationManager>().Uri, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("env:MAUI_DB")]
    [InlineData(null)]
    public void ConnectionDetailPage_ShowsTheSecretReferenceInsteadOfAPasswordField(string? credentialReference)
    {
        using var ctx = new BunitContext();
        var connectionId = "33333333-0000-4000-8000-000000000003";
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        ctx.Services.AddSingleton<IOperateTransitionDataSource>(OverhaulOperateDataSource.WithConnection(connectionId));
        ctx.Services.AddSingleton<IConsoleConnectionCreateOperation>(new OverhaulConnectionOperation
        {
            Detail = MauiDetail(connectionId) with
            {
                CredentialReference = credentialReference,
                Port = credentialReference is null ? 5432 : null
            }
        });
        ctx.Services.AddSingleton<IServiceLayerPublishOperation>(OverhaulPublishOperation.WithTable("parcels", "MultiPolygon"));

        var page = ctx.Render<OperateConnectionDetailPage>(p => p.Add(x => x.ConnectionId, connectionId));
        page.Find("[data-connection-edit-toggle]").Click();

        Assert.Equal(credentialReference is null, page.FindAll("[data-edit-password]").Count == 1);
        Assert.Equal(credentialReference, page.FindAll("[data-edit-credential-reference] code").SingleOrDefault()?.TextContent);
    }

    [Fact]
    public void ConnectionsPage_LabelsRowActionsAndHandlesThrownErrors()
    {
        using var ctx = new BunitContext();
        var connectionId = "44444444-0000-4000-8000-000000000004";
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        ctx.Services.AddSingleton<IOperateTransitionDataSource>(OverhaulOperateDataSource.WithConnection(connectionId));
        ctx.Services.AddSingleton<IConsoleConnectionCreateOperation>(new ThrowingConnectionOperation());

        var page = ctx.Render<OperateConnectionsPage>();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll($"[data-connection-row='{connectionId}']")));

        Assert.Contains("maui-db", page.Find($"[data-connection-row-test='{connectionId}']").GetAttribute("aria-label"), StringComparison.Ordinal);
        Assert.Contains("maui-db", page.Find($"[data-connection-row-manage='{connectionId}']").GetAttribute("aria-label"), StringComparison.Ordinal);
        Assert.Contains("maui-db", page.Find($"[data-connection-row-delete='{connectionId}']").GetAttribute("aria-label"), StringComparison.Ordinal);

        page.Find($"[data-connection-row-test='{connectionId}']").Click();
        page.WaitForAssertion(() =>
        {
            var notice = page.Find("[data-connection-action-result]");
            Assert.Equal("alert", notice.GetAttribute("role"));
            Assert.Contains("Test failed", notice.TextContent, StringComparison.Ordinal);
        });

        page.Find($"[data-connection-row-delete='{connectionId}']").Click();
        Assert.Contains("maui-db", page.Find($"[data-connection-row-delete-confirm='{connectionId}']").GetAttribute("aria-label"), StringComparison.Ordinal);
        page.Find($"[data-connection-row-delete-confirm='{connectionId}']").Click();
        page.WaitForAssertion(() =>
        {
            var notice = page.Find("[data-connection-action-result]");
            Assert.Equal("alert", notice.GetAttribute("role"));
            Assert.Contains("Could not delete maui-db", notice.TextContent, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void ConnectionsPage_WhenLoadThrows_ShowsErrorAlertInsteadOfEmptyState()
    {
        using var ctx = new BunitContext();
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        ctx.Services.AddSingleton<IOperateTransitionDataSource>(new ThrowingConnectionsDataSource());

        var page = ctx.Render<OperateConnectionsPage>();

        page.WaitForAssertion(() =>
        {
            var alert = page.Find("[data-connections-load-error]");
            Assert.Equal("alert", alert.GetAttribute("role"));
            Assert.Contains("Could not read data connections", alert.TextContent, StringComparison.Ordinal);
        });
    }

    private sealed class ThrowingConnectionOperation : IConsoleConnectionCreateOperation
    {
        public Task<ConsoleConnectionProviderAvailability> GetProviderAvailabilityAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new ConsoleConnectionProviderAvailability { InstalledProviders = ["postgis"] });
        public Task<ConsoleConnectionCreateResult> CreateAsync(ConsoleConnectionCreateCommand command, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Create boom");
        public Task<ConsoleConnectionTestOutcome> TestAsync(ConsoleConnectionCreateCommand command, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Test boom");
        public Task<ConsoleConnectionTestOutcome> TestExistingAsync(string connectionId, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Test boom");
        public Task<ConsoleConnectionDetail?> GetDetailAsync(string connectionId, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Detail boom");
        public Task<ConsoleConnectionCreateResult> UpdateAsync(string connectionId, ConsoleConnectionUpdateCommand command, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Update boom");
        public Task<ConsoleConnectionDeleteResult> DeleteAsync(string connectionId, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Delete boom");
    }

    private sealed class ThrowingConnectionsDataSource : IOperateTransitionDataSource
    {
        public Task<OperateConnectionsView> GetConnectionsViewAsync(CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Load boom");
        public Task<OperateTransitionWorkspace> GetWorkspaceAsync(CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Load boom");
        public Task<OperateConnectionSummary?> FindConnectionAsync(string connectionId, CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();
        public Task<OperateResourceEditPreview?> FindResourceEditAsync(string resourceId, CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();
        public Task<OperateServiceDetail?> FindServiceAsync(string serviceName, CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();
    }

    private static HonuaAdminOperateHttpClient CreateClient(ScriptedConnectionHandler handler) =>
        new(new HttpClient(handler), new(new Uri("https://server.example")));

    private static IRenderedComponent<OperateConnectionNewPage> RenderNewConnectionPage(BunitContext ctx, OverhaulConnectionOperation connections)
    {
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        ctx.Services.AddSingleton<IOperateTransitionDataSource>(new OverhaulOperateDataSource());
        ctx.Services.AddSingleton<IConsoleConnectionCreateOperation>(connections);
        return ctx.Render<OperateConnectionNewPage>();
    }

    private static ConsoleConnectionDetail MauiDetail(string connectionId) => new()
    {
        ConnectionId = connectionId,
        Name = "maui-db",
        Host = "db.local",
        Port = 5432,
        DatabaseName = "maui",
        Username = "postgres",
        Provider = "postgis",
        SslMode = "Prefer",
        Description = "Maui GIS"
    };
}
