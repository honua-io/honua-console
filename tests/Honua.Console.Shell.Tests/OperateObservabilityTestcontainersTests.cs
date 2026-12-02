using System.Net;
using System.Text.Json;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using DotNet.Testcontainers.Images;
using DotNet.Testcontainers.Networks;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Testcontainers.PostgreSql;

namespace Honua.Console.Shell.Tests;

public sealed class OperateObservabilityTestcontainersTests
{
    private const string ServerImageEnvironmentVariable = "HONUA_CONSOLE_OPERATE_SERVER_IMAGE";
    private const string ServerContextEnvironmentVariable = "HONUA_CONSOLE_OPERATE_SERVER_CONTEXT";
    private const string ServerDockerfileEnvironmentVariable = "HONUA_CONSOLE_OPERATE_SERVER_DOCKERFILE";
    private const string FixtureProfile = "console-testcontainers-v1";
    private const string FixtureServiceId = "operate-fixture-console";
    private const string FixtureCorrelationId = "corr-operate-fixture-001";
    private const string FixtureFailedJobId = "operate-fixture-job-failed";
    private const string FixtureInvestigationTitle = "Operate fixture harbor alert triage";

    [SkippableFact]
    [Trait("Category", "Testcontainers")]
    public async Task OperatePageRendersLiveHonuaServerDataFromTestcontainers()
    {
        var suffix = Guid.NewGuid().ToString("N");
        string? serverImage = null;
        IFutureDockerImage? builtServerImage = null;
        var database = "honua_console_operate";
        var username = "honua";
        var password = "honua_password";
        // Build the Docker network INSIDE the try (NetworkBuilder.Build() pings the Docker daemon to
        // validate, so when Docker is unavailable it must convert to a Skip via the IsDockerUnavailable
        // catch below, not a hard failure). Resolve the server image first so the env-driven Skip.If in
        // ResolveServerImageAsync fires before any Docker call when no server image/context is configured.
        INetwork? network = null;
        PostgreSqlContainer? postgres = null;
        IContainer? server = null;

        try
        {
            (serverImage, builtServerImage) = await ResolveServerImageAsync(suffix);
            network = new NetworkBuilder()
                .WithName($"honua-console-operate-{suffix}")
                .Build();
            await network.CreateAsync();
            postgres = new PostgreSqlBuilder("postgis/postgis:16-3.4")
                .WithDatabase(database)
                .WithUsername(username)
                .WithPassword(password)
                .WithNetwork(network)
                .WithNetworkAliases("postgres")
                .Build();
            await postgres.StartAsync();

            server = new ContainerBuilder(serverImage!)
                .WithNetwork(network)
                .WithPortBinding(8080, assignRandomHostPort: true)
                .WithEnvironment("ASPNETCORE_ENVIRONMENT", "Test")
                // appsettings.Test.json turns these experimental warehouse providers on, and the
                // PostGIS-only serving image refuses to start with any additional data store enabled.
                .WithEnvironment("Experimental__Features__RedshiftProvider", "false")
                .WithEnvironment("Experimental__Features__SnowflakeProvider", "false")
                .WithEnvironment("HONUA_DEV_AUTH", "true")
                .WithEnvironment("HONUA_DEV_AUTH_ALLOW_BYPASS", "true")
                // Alert processing refuses to start with tenant resolution on (the server
                // default): its stores are instance-wide, so alerts need a single-tenant instance.
                // Observability alert endpoints and stores also require the alerts.geofence
                // preview capability opt-in.
                .WithEnvironment("MultiTenancy__Enabled", "false")
                .WithEnvironment("Capabilities__Experimental__alerts.geofence__Enabled", "true")
                .WithEnvironment("Alerts__Enabled", "true")
                .WithEnvironment("Alerts__Edition", "Enterprise")
                .WithEnvironment("OperateObservabilityFixture__Enabled", "true")
                .WithEnvironment("OperateObservabilityFixture__Profile", FixtureProfile)
                .WithEnvironment("OperateObservabilityFixture__SeedOnStartup", "false")
                .WithEnvironment(
                    "ConnectionStrings__DefaultConnection",
                    $"Host=postgres;Port=5432;Database={database};Username={username};Password={password}")
                .WithWaitStrategy(Wait.ForUnixContainer()
                    .UntilHttpRequestIsSucceeded(request => request
                        .ForPort(8080)
                        .ForPath("/healthz/live")))
                .Build();
            await server.StartAsync();

            var baseUri = new Uri($"http://localhost:{server.GetMappedPublicPort(8080).ToString(System.Globalization.CultureInfo.InvariantCulture)}");
            using var seedClient = new HttpClient { BaseAddress = baseUri };
            await PublishFixtureServiceAsync(seedClient, postgres, baseUri);
            var fixture = await SeedOperateFixtureAsync(seedClient);
            Assert.True(fixture.GetProperty("sourceHydrated").GetBoolean());
            Assert.Equal(FixtureServiceId, fixture.GetProperty("serviceId").GetString());
            Assert.Equal(FixtureCorrelationId, fixture.GetProperty("correlationId").GetString());
            await AssertOperateSurfaceContainsAsync(seedClient, fixture.GetProperty("links").GetProperty("events").GetString(), "events", "audit");
            await AssertOperateSurfaceContainsAsync(seedClient, fixture.GetProperty("links").GetProperty("alerts").GetString(), "alerts", FixtureServiceId);
            await AssertOperateSurfaceContainsAsync(seedClient, fixture.GetProperty("links").GetProperty("jobs").GetString(), "jobs", FixtureFailedJobId);
            await AssertOperateSurfaceContainsAsync(seedClient, fixture.GetProperty("links").GetProperty("logs").GetString(), "logs", FixtureCorrelationId);

            var operateClient = new HttpConsoleOperateObservabilityClient(
                new HttpClient(),
                new InMemoryConsoleEnvironmentProfileStore(
                    [
                        new ConsoleEnvironmentProfile
                        {
                            Id = "testcontainers",
                            DisplayName = "Testcontainers Honua Server",
                            ServerBaseUri = baseUri,
                            Account = new ConsoleAccountBinding
                            {
                                AuthMode = ConsoleAccountAuthMode.AccountRbac,
                                AccountId = "operator.testcontainers"
                            }
                        }
                    ],
                    activeProfileId: "testcontainers"),
                new InMemoryConsoleAccountSessionStore());

            var services = new ServiceCollection();
            services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
            services.AddSingleton<IConsoleOperateObservabilityClient>(operateClient);
            services.AddSingleton<NavigationManager>(new TestPageNavigationManager("operate/activity"));
            // Advertise both live surfaces exercised by this render fixture.
            services.AddSingleton<IConsoleCapabilityManifest>(
                new ConsoleCapabilityManifest(
                    [ConsoleCapabilityKeys.SiemInvestigations, ConsoleCapabilityKeys.RealtimeAlerting]));
            services.AddSingleton<Microsoft.AspNetCore.Components.NavigationManager, StaticRenderNavigationManager>();
            var provider = services.BuildServiceProvider();

            await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
            var html = await renderer.Dispatcher.InvokeAsync(async () =>
            {
                var output = await renderer.RenderComponentAsync<OperateObservabilityPage>();
                return output.ToHtmlString();
            });

            Assert.Contains("Testcontainers Honua Server", html);
            Assert.Contains("alert_rule.create", html);
            // The seeded geofence alert rule (zone-bound "Harbor Entry Testcontainers") renders its
            // rule-type cell as "geofence:{trigger}" in the Rules section, proving the live alert-rule
            // surface is bound to real server data. (The earlier "minSeverity" expectation was stale:
            // it is only an events-query parameter name, never a rendered rule-editor element, so it
            // never appeared in the page markup.)
            Assert.Contains("geofence:enter", html);
            Assert.Contains("Harbor Entry Testcontainers", html);
            Assert.Contains("Honolulu Harbor Testcontainers", html);
            Assert.Contains(FixtureFailedJobId, html);
            // The investigations card renders the seeded investigation's Title (live server data),
            // not its raw resource id, so assert the rendered title. (The earlier assertion on the
            // raw "inv-operate-fixture-console" id was stale: that id is not projected into the
            // investigations card markup.)
            Assert.Contains(FixtureInvestigationTitle, html);
            Assert.Contains(FixtureCorrelationId, html);
            Assert.DoesNotContain("OperateObservabilityFixture.Default", html);
            Assert.DoesNotContain("job-publish-001", html);
        }
        catch (Exception ex) when (IsDockerUnavailable(ex))
        {
            throw new SkipException($"Docker is unavailable for Testcontainers: {ex.Message}");
        }
        finally
        {
            if (server is not null)
            {
                await server.DisposeAsync();
            }

            if (postgres is not null)
            {
                await postgres.DisposeAsync();
            }

            if (network is not null)
            {
                await network.DisposeAsync();
            }

            if (builtServerImage is not null)
            {
                await builtServerImage.DeleteAsync();
            }
        }
    }

    private static async Task<(string Image, IFutureDockerImage? BuiltImage)> ResolveServerImageAsync(string suffix)
    {
        var configuredImage = Environment.GetEnvironmentVariable(ServerImageEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(configuredImage))
        {
            return (configuredImage, null);
        }

        var contextDirectory = Environment.GetEnvironmentVariable(ServerContextEnvironmentVariable);
        Skip.If(
            string.IsNullOrWhiteSpace(contextDirectory),
            $"{ServerImageEnvironmentVariable} is not set and {ServerContextEnvironmentVariable} is not set. Set one of them to run this integration test against a honua-server build containing admin Operate endpoints.");
        Skip.If(
            !Directory.Exists(contextDirectory),
            $"{ServerContextEnvironmentVariable} points to a directory that does not exist: {contextDirectory}");

        var dockerfile = Environment.GetEnvironmentVariable(ServerDockerfileEnvironmentVariable);
        if (string.IsNullOrWhiteSpace(dockerfile))
        {
            dockerfile = "Dockerfile";
        }

        var imageName = $"honua-console-operate-server:{suffix}";
        var image = new ImageFromDockerfileBuilder()
            .WithName(imageName)
            .WithContextDirectory(contextDirectory!)
            .WithDockerfile(dockerfile)
            .WithDeleteIfExists(true)
            .Build();
        await image.CreateAsync();
        return (imageName, image);
    }

    private static async Task PublishFixtureServiceAsync(HttpClient http, PostgreSqlContainer postgres, Uri baseUri)
    {
        // Alert fixture rows alone do not publish their service into the metadata catalog. Arrange a
        // real service through the same connection/publish operation the Console uses, so service-scoped
        // rule enumeration can discover it without guessed ids or an unscoped alert-list fallback.
        var seed = await postgres.ExecScriptAsync("""
            CREATE TABLE public.console_operate_points (
                id BIGSERIAL PRIMARY KEY,
                name TEXT NOT NULL,
                geom geometry(Point, 4326)
            );
            INSERT INTO public.console_operate_points (name, geom)
            VALUES ('Harbor', ST_SetSRID(ST_MakePoint(-157.8650, 21.3030), 4326));
            """);
        Assert.True(seed.ExitCode == 0, seed.Stderr);
        var admin = new HonuaAdminOperateHttpClient(http, new HonuaAdminOperateClientOptions(baseUri));
        var connection = await admin.CreateConnectionAsync(new HonuaAdminCreateConnectionRequest
        {
            Name = "Operate observability fixture",
            Host = "postgres",
            Port = 5432,
            DatabaseName = "honua_console_operate",
            Username = "honua",
            Password = "honua_password"
        });
        Assert.True(connection.Data is not null, connection.Issue?.Detail);
        var published = await new HonuaServerServiceLayerPublishOperation(admin).PublishAsync(new ServiceLayerPublishCommand
        {
            ConnectionId = connection.Data!.ConnectionId.ToString("D"),
            Schema = "public",
            Table = "console_operate_points",
            LayerName = "Harbor observations",
            ServiceName = FixtureServiceId,
            GeometryColumn = "geom",
            GeometryType = "Point",
            Srid = 4326,
            PrimaryKey = "id",
            Fields = ["id", "name"],
            Enabled = true
        });
        Assert.True(published.Succeeded, published.Detail);
        var catalog = await admin.ListServicesAsync(HonuaAdminCatalogQuery.First);
        Assert.True(catalog.Data is not null, catalog.Issue?.Detail);
        Assert.Contains(catalog.Data!.Items, service => service.ServiceName == FixtureServiceId);
    }

    private static async Task<JsonElement> SeedOperateFixtureAsync(HttpClient client)
    {
        using var response = await client.PostAsync($"/api/v1/admin/dev/fixtures/operate-observability/{FixtureProfile}", content: null);
        await EnsureSuccessAsync(response, "seed Operate observability fixture");
        return await ReadRootElementAsync(response);
    }

    private static async Task AssertOperateSurfaceContainsAsync(HttpClient client, string? path, string surface, string expected)
    {
        Assert.False(string.IsNullOrWhiteSpace(path));
        using var response = await client.GetAsync(path);
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync();
            Assert.Fail($"Operate {surface} surface was unavailable at {path}: {(int)response.StatusCode} {response.ReasonPhrase}. {body}");
        }

        var text = await response.Content.ReadAsStringAsync();
        Assert.Contains(expected, text, StringComparison.Ordinal);
    }

    private static async Task<JsonElement> ReadRootElementAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response, string operation)
    {
        if (response.StatusCode is < HttpStatusCode.OK or >= HttpStatusCode.MultipleChoices)
        {
            var body = await response.Content.ReadAsStringAsync();
            Assert.Fail($"Failed to {operation}: {(int)response.StatusCode} {response.ReasonPhrase}. {body}");
        }
    }

    private static bool IsDockerUnavailable(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            var name = current.GetType().FullName ?? current.GetType().Name;
            if (name.Contains("DockerUnavailable", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (current.Message.Contains("Docker is either not running", StringComparison.OrdinalIgnoreCase)
                || current.Message.Contains("Cannot connect to the Docker daemon", StringComparison.OrdinalIgnoreCase)
                || current.Message.Contains("error during connect", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
