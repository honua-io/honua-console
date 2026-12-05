using System.Net;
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
    public async Task ConnectionOperation_DiscoversDatabasesAndReadsDetailFromServerContracts()
    {
        var handler = new ScriptedConnectionHandler(MauiConnectionId);
        using var client = CreateClient(handler);
        var operation = new HonuaServerConsoleConnectionCreateOperation(client);

        var discovered = await operation.DiscoverDatabasesAsync(DraftCommand("Prefer"));
        Assert.True(discovered.Succeeded);
        Assert.Equal(["maui_gis", "parcels_prod"], discovered.Databases);
        Assert.Contains("POST /api/v1/admin/connections/discover-databases", handler.Requests);

        var detail = await operation.GetDetailAsync(MauiConnectionId.ToString("D"));
        Assert.NotNull(detail);
        Assert.Equal("db.internal", detail!.Host);
        Assert.Equal("Prefer", detail.SslMode);
    }

    [Fact]
    public async Task ConnectionOperation_UpdatesAndDeletesAndReportsDiscoveryUnsupportedOnOlderServers()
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

        handler.DiscoverStatus = HttpStatusCode.NotFound;
        var unsupported = await operation.DiscoverDatabasesAsync(DraftCommand(ConsoleSslModes.Default));
        Assert.False(unsupported.Succeeded);
        Assert.True(unsupported.Unsupported);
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
    public void ConnectionNewPage_DiscoversDatabasesAndBuildsAStructuredSecretReference()
    {
        using var ctx = new BunitContext();
        var page = RenderNewConnectionPage(ctx, new OverhaulConnectionOperation
        {
            DiscoveryResult = new ConsoleDatabaseDiscoveryResult
            {
                Succeeded = true,
                State = "Discovered",
                Detail = "Found 2 databases.",
                Databases = ["honua_maui", "postgres"]
            }
        });

        page.Find("input[placeholder='db-prod.honua.internal']").Input("db.maui.local");
        page.Find("input[placeholder='honua_reader']").Input("postgres");
        page.Find("input[type='password']").Input("secret-pass");
        page.Find("[data-discover-databases]").Click();
        var databases = page.Find("[data-discovered-databases]");
        Assert.Contains("honua_maui", databases.InnerHtml, StringComparison.Ordinal);
        Assert.Contains("postgres", databases.InnerHtml, StringComparison.Ordinal);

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

    private static HonuaAdminOperateHttpClient CreateClient(ScriptedConnectionHandler handler) =>
        new(new HttpClient(handler), new(new Uri("https://server.example")));

    private static ConsoleConnectionCreateCommand DraftCommand(string sslMode) => new()
    {
        Name = "draft",
        Provider = "postgis",
        Host = "db.internal",
        Port = 5432,
        Username = "gis",
        Password = "secret",
        SslMode = sslMode
    };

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
