namespace Honua.Console.IntegrationTests;

public abstract class HonuaServerFixtureBase : IAsyncLifetime
{
    private HonuaServerTestcontainer? _container;

    public LiveServerIntegrationOptions Options => field ??= Configure(LiveServerIntegrationOptions.Load());

    public string? SkipReason { get; protected set; } = LiveServerIntegrationOptions.GetStudioSkipReason();

    public Uri BaseAddress { get; protected set; } = new("https://localhost");

    public string? PostgresConnectionString { get; protected set; }

    protected virtual string? ExternalBaseUriSkipReason => null;

    protected virtual LiveServerIntegrationOptions Configure(LiveServerIntegrationOptions options) => options;

    public async Task InitializeAsync()
    {
        if (SkipReason is not null)
        {
            return;
        }

        if (Options.ExternalBaseUri is not null)
        {
            BaseAddress = Options.ExternalBaseUri;
            if (ExternalBaseUriSkipReason is { } reason)
            {
                SkipReason = reason;
            }

            return;
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        _container = await HonuaServerTestcontainer.StartAsync(Options, timeout.Token).ConfigureAwait(false);
        BaseAddress = _container.BaseAddress;
        PostgresConnectionString = _container.PostgresConnectionString;
    }

    public async Task DisposeAsync()
    {
        if (_container is not null)
        {
            await _container.DisposeAsync().ConfigureAwait(false);
            _container = null;
        }
    }

    protected HttpClient CreateLoopbackClient()
    {
        var handler = new HttpClientHandler();
        if (string.Equals(BaseAddress.Scheme, "https", StringComparison.OrdinalIgnoreCase))
        {
            handler.ServerCertificateCustomValidationCallback =
                HttpClientHandler.DangerousAcceptAnyServerCertificateValidator;
        }

        return new HttpClient(handler) { BaseAddress = BaseAddress };
    }
}
