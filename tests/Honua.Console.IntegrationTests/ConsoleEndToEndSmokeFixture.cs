using Honua.Console.Contracts;

namespace Honua.Console.IntegrationTests;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ConsoleEndToEndSmokeCollection : ICollectionFixture<ConsoleEndToEndSmokeFixture>
{
    public const string Name = "ConsoleEndToEndSmoke";
}

// Boots one real honua-server (with PostgreSQL/PostGIS) via Testcontainers so the Console end-to-end
// smoke drives the catalog, Studio host and operate/publishing chain against a single live server.
// Off by default; skips cleanly when the opt-in flag (HONUA_CONSOLE_INTEGRATION /
// HONUA_CONSOLE_RUN_LIVE_SERVER_TESTS), server image or admin API key is absent, or Docker is unavailable.
// Once opted in, container startup failures fail loudly instead of silently skipping.
public sealed class ConsoleEndToEndSmokeFixture : IAsyncLifetime
{
    private HonuaServerTestcontainer? _container;

    public LiveServerIntegrationOptions Options { get; } = LiveServerIntegrationOptions.Load();

    public string? SkipReason { get; private set; } = LiveServerIntegrationOptions.GetEndToEndSkipReason();

    public Uri BaseAddress { get; private set; } = new("https://localhost");

    public string ServerImageOrOrigin =>
        Options.ExternalBaseUri?.ToString() ?? Options.ServerImage ?? "(unknown)";

    public async Task InitializeAsync()
    {
        if (SkipReason is not null)
        {
            return;
        }

        if (Options.ExternalBaseUri is not null)
        {
            BaseAddress = Options.ExternalBaseUri;
            return;
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        _container = await HonuaServerTestcontainer.StartAsync(Options, timeout.Token).ConfigureAwait(false);
        BaseAddress = _container.BaseAddress;
    }

    public async Task DisposeAsync()
    {
        if (_container is not null)
        {
            await _container.DisposeAsync().ConfigureAwait(false);
            _container = null;
        }
    }

    public IHonuaConsoleContentClient CreateContentClient() =>
        new HonuaConsoleContentHttpClient(
            CreateHttpClient(),
            new HonuaConsoleContentClientOptions(BaseAddress, Options.StudioAdminApiKey));

    public IHonuaContentPublicationClient CreatePublicationClient() =>
        new HonuaContentPublicationHttpClient(
            CreateHttpClient(),
            new HonuaContentPublicationClientOptions(BaseAddress, Options.StudioAdminApiKey));

    public HttpClient CreateHttpClient()
    {
        var handler = new HttpClientHandler();
        if (string.Equals(BaseAddress.Scheme, "https", StringComparison.OrdinalIgnoreCase))
        {
            handler.ServerCertificateCustomValidationCallback =
                HttpClientHandler.DangerousAcceptAnyServerCertificateValidator;
        }

        var client = new HttpClient(handler) { BaseAddress = BaseAddress };
        if (!string.IsNullOrWhiteSpace(Options.StudioAdminApiKey))
        {
            client.DefaultRequestHeaders.TryAddWithoutValidation("X-API-Key", Options.StudioAdminApiKey);
        }

        return client;
    }
}
