using System.Security.Cryptography;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using DotNet.Testcontainers.Networks;
using Testcontainers.PostgreSql;

namespace Honua.Console.IntegrationTests;

// StartAsync throws when Docker, the image or server readiness is unavailable; fixtures fail loudly once opted in.
internal sealed class HonuaServerTestcontainer : IAsyncDisposable
{
    private INetwork? _network;
    private PostgreSqlContainer? _postgres;
    private IContainer? _server;
    private IContainer? _kms;

    private HonuaServerTestcontainer(
        INetwork network,
        PostgreSqlContainer postgres,
        IContainer server,
        IContainer kms,
        Uri baseAddress,
        string postgresConnectionString)
    {
        _network = network;
        _postgres = postgres;
        _server = server;
        _kms = kms;
        BaseAddress = baseAddress;
        PostgresConnectionString = postgresConnectionString;
    }

    public Uri BaseAddress { get; }

    // The exposed seeding port reaches the same database the server uses over the Docker network.
    public string PostgresConnectionString { get; }

    public static async Task<HonuaServerTestcontainer> StartAsync(
        LiveServerIntegrationOptions options,
        CancellationToken cancellationToken)
    {
        INetwork? network = null;
        PostgreSqlContainer? postgres = null;
        IContainer? server = null;
        IContainer? kms = null;
        try
        {
            network = new NetworkBuilder().Build();

            // Production deliberately rejects the repository's example credentials.
            // Other fixtures register this database using the shared development DSN.
            var isProduction = string.Equals(
                options.BuildServerEnvironment(string.Empty).GetValueOrDefault("ASPNETCORE_ENVIRONMENT"),
                "Production",
                StringComparison.OrdinalIgnoreCase);
            var databasePassword = isProduction
                ? Convert.ToHexString(RandomNumberGenerator.GetBytes(32))
                : "honua";

            postgres = new PostgreSqlBuilder()
                .WithImage("postgis/postgis:16-3.4")
                .WithNetwork(network)
                .WithNetworkAliases("postgres")
                .WithDatabase("honua")
                .WithUsername("honua")
                .WithPassword(databasePassword)
                .Build();
            await postgres.StartAsync(cancellationToken).ConfigureAwait(false);

            kms = new ContainerBuilder("localstack/localstack:3.6.0")
                .WithNetwork(network)
                .WithNetworkAliases("kms")
                .WithEnvironment("SERVICES", "kms")
                .WithEnvironment("AWS_DEFAULT_REGION", "us-east-1")
                .WithEnvironment("AWS_ACCESS_KEY_ID", "test")
                .WithEnvironment("AWS_SECRET_ACCESS_KEY", "test")
                .WithWaitStrategy(Wait.ForUnixContainer().UntilCommandIsCompleted("awslocal", "kms", "list-keys"))
                .Build();
            await kms.StartAsync(cancellationToken).ConfigureAwait(false);
            var ringKeyArn = await CreateKeyAsync(kms, cancellationToken).ConfigureAwait(false);
            var connectionKeyArn = await CreateKeyAsync(kms, cancellationToken).ConfigureAwait(false);

            var connectionString = new Npgsql.NpgsqlConnectionStringBuilder
            {
                Host = "postgres",
                Port = 5432,
                Database = "honua",
                Username = "honua",
                Password = databasePassword
            }.ConnectionString;
            var useTls = string.Equals(options.ServerScheme, "https", StringComparison.OrdinalIgnoreCase);

            var builder = new ContainerBuilder(options.ServerImage!)
                .WithNetwork(network)
                .WithPortBinding(options.ServerPort, assignRandomHostPort: true)
                .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(request =>
                {
                    request = request
                        .ForPort(options.ServerPort)
                        .ForPath(options.ServerHealthPath)
                        .ForStatusCodeMatching(code => (int)code is >= 200 and < 500);

                    if (useTls)
                    {
                        // The fixture server presents a self-signed/dev certificate; accept it for the readiness probe only.
                        request = request
                            .UsingTls()
                            .UsingHttpMessageHandler(new HttpClientHandler
                            {
                                ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator
                            });
                    }

                    return request;
                }));

            foreach (var (key, value) in options.BuildServerEnvironment(connectionString))
            {
                builder = builder.WithEnvironment(key, value);
            }

            builder = builder
                .WithEnvironment("AWS_REGION", "us-east-1")
                .WithEnvironment("AWS_ACCESS_KEY_ID", "test")
                .WithEnvironment("AWS_SECRET_ACCESS_KEY", "test")
                .WithEnvironment("AWS_ENDPOINT_URL_KMS", "http://kms:4566")
                .WithEnvironment("Operations__SecretChannel__KeyRingProvider", "AwsKms")
                .WithEnvironment("Operations__SecretChannel__AwsKmsKeyArn", ringKeyArn)
                .WithEnvironment("Operations__SecretChannel__AwsKmsConnectionKeyArn", connectionKeyArn);

            server = builder.Build();
            await server.StartAsync(cancellationToken).ConfigureAwait(false);

            var baseAddress = new UriBuilder(
                options.ServerScheme,
                server.Hostname,
                server.GetMappedPublicPort(options.ServerPort)).Uri;
            // The PostgreSqlContainer's own connection string targets the mapped host port, so a test on the
            // host can seed the very database the server reaches over the Docker network (host=postgres).
            var postgresConnectionString = postgres.GetConnectionString();
            return new HonuaServerTestcontainer(network, postgres, server, kms, baseAddress, postgresConnectionString);
        }
        catch
        {
            await DisposeQuietlyAsync(server, kms, postgres, network).ConfigureAwait(false);
            throw;
        }
    }

    private static async Task<string> CreateKeyAsync(IContainer kms, CancellationToken cancellationToken)
    {
        var result = await kms.ExecAsync(
            ["awslocal", "kms", "create-key", "--query", "KeyMetadata.Arn", "--output", "text"],
            cancellationToken).ConfigureAwait(false);
        var arn = result.Stdout.Trim();
        if (result.ExitCode != 0 || !arn.StartsWith("arn:aws:kms:", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Could not provision a test KMS key (exit code {result.ExitCode}).");
        }

        return arn;
    }

    public async ValueTask DisposeAsync()
    {
        await DisposeQuietlyAsync(_server, _kms, _postgres, _network).ConfigureAwait(false);
        _server = null;
        _kms = null;
        _postgres = null;
        _network = null;
    }

    private static async ValueTask DisposeQuietlyAsync(
        IContainer? server,
        IContainer? kms,
        PostgreSqlContainer? postgres,
        INetwork? network)
    {
        if (server is not null)
        {
            var evidenceDirectory = Environment.GetEnvironmentVariable("HONUA_CONSOLE_SERVER_LOG_DIR");
            if (!string.IsNullOrWhiteSpace(evidenceDirectory))
            {
                try
                {
                    Directory.CreateDirectory(evidenceDirectory);
                    var (stdout, stderr) = await server.GetLogsAsync().ConfigureAwait(false);
                    await File.WriteAllTextAsync(Path.Combine(evidenceDirectory, $"{server.Id}.log"), stdout + stderr)
                        .ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is not OutOfMemoryException)
                {
                    System.Console.Error.WriteLine($"Could not retain server logs: {exception.Message}");
                }
            }

            await server.DisposeAsync().ConfigureAwait(false);
        }

        if (kms is not null)
        {
            await kms.DisposeAsync().ConfigureAwait(false);
        }

        if (postgres is not null)
        {
            await postgres.DisposeAsync().ConfigureAwait(false);
        }

        if (network is not null)
        {
            await network.DisposeAsync().ConfigureAwait(false);
        }
    }
}
