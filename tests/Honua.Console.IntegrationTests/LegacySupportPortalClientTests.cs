using System.Net;
using System.Text;
using System.Text.Json;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Honua.Console.Web;
using Honua.Console.Web.Auth;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed class LegacySupportPortalClientTests
{
    private const string ConfiguredKey = "honua-support-circuit-key-secret-42";

    [Fact]
    public async Task FailsClosedWithForbiddenWhenNoOperatorIsResolved()
    {
        var upstream = new StubUpstreamHandler("""[]""");
        using var provider = BuildProvider(new ProviderOptions { ApiKey = ConfiguredKey, Upstream = upstream });
        var client = provider.GetRequiredService<IConsoleSupportPortalClient>();

        var result = await client.ListTicketsAsync();

        Assert.Equal(OperateSectionStatus.Forbidden, result.Status);
        Assert.Equal(0, upstream.Calls);
    }

    [Fact]
    public async Task ReturnsUnsupportedWhenOperatorIsSignedInButSupportBindingIsUnconfigured()
    {
        var upstream = new StubUpstreamHandler("""[]""");
        using var provider = BuildProvider(new ProviderOptions { OperatorKey = "op-1", Upstream = upstream });
        var client = provider.GetRequiredService<IConsoleSupportPortalClient>();

        var result = await client.ListAdvisoriesAsync();

        Assert.Equal(OperateSectionStatus.Unsupported, result.Status);
        Assert.Contains("HonuaSupport:BaseUrl", result.Message);
        Assert.Equal(0, upstream.Calls);
    }

    [Fact]
    public async Task AuthenticatedOperatorCanReadAndRunEnrichedPreflightWithoutLoopbackCookies()
    {
        var upstream = new StubUpstreamHandler("""{"compatibility":{"summary":"compatible"},"knownIssues":[],"redactions":[]}""");
        using var provider = BuildProvider(new ProviderOptions
        {
            OperatorKey = "op-1",
            BaseUrl = "https://support.honua.example",
            ApiKey = ConfiguredKey,
            ServerVersion = "2026.1.0-rc.3",
            Upstream = upstream
        });
        var client = provider.GetRequiredService<IConsoleSupportPortalClient>();

        var result = await client.RunPreflightAsync(new SupportPreflightRequest { Symptoms = "Tiles timeout" });

        Assert.True(result.IsAllowed);
        Assert.Equal("compatible", result.Value?.Compatibility?.Summary);
        Assert.Equal(1, upstream.Calls);
        Assert.Equal("Bearer", upstream.LastAuthorizationScheme);
        Assert.Equal(ConfiguredKey, upstream.LastAuthorizationParameter);
        using var payload = JsonDocument.Parse(upstream.LastRequestBody!);
        Assert.Equal("2026.1.0-rc.3", payload.RootElement.GetProperty("clientContext").GetProperty("serverVersion").GetString());
        Assert.Equal("production", payload.RootElement.GetProperty("environment").GetString());
    }

    [Theory]
    [InlineData("../escape")]
    [InlineData("ticket/1")]
    [InlineData(" ")]
    public async Task RejectsUnsafeTicketIdentifiersWithoutCallingUpstream(string badId)
    {
        var upstream = new StubUpstreamHandler("""{"ticketId":"x"}""");
        using var provider = BuildProvider(new ProviderOptions
        {
            OperatorKey = "op-1",
            BaseUrl = "https://support.honua.example",
            ApiKey = ConfiguredKey,
            Upstream = upstream
        });
        var client = provider.GetRequiredService<IConsoleSupportPortalClient>();

        var revoke = await client.RevokeAccessAsync(badId, "stop");

        Assert.Equal(OperateSectionStatus.Rejected, revoke.Status);
        Assert.Equal(0, upstream.Calls);
    }

    [Fact]
    public async Task BoundedStreamReaderEnforcesExactByteLimit()
    {
        using var exact = new MemoryStream(Encoding.UTF8.GetBytes("abcd"));
        var ok = await BoundedStreamReader.ReadBytesOrNullAsync(exact, 4, CancellationToken.None);
        Assert.Equal("abcd", Encoding.UTF8.GetString(ok!));

        using var oversize = new MemoryStream(Encoding.UTF8.GetBytes("abcde"));
        var rejected = await BoundedStreamReader.ReadBytesOrNullAsync(oversize, 4, CancellationToken.None);
        Assert.Null(rejected);
    }

    private static ServiceProvider BuildProvider(ProviderOptions options)
    {
        var settings = new Dictionary<string, string?>();
        if (options.BaseUrl is not null) settings["HonuaSupport:BaseUrl"] = options.BaseUrl;
        if (options.ApiKey is not null) settings["HonuaSupport:ApiKey"] = options.ApiKey;
        var config = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(config);
        services.AddSingleton<IConsoleOperatorContext>(new FixedOperatorContext(options.OperatorKey));
        services.AddSingleton<IConsoleEnvironmentProfileStore>(new InMemoryConsoleEnvironmentProfileStore([
            new ConsoleEnvironmentProfile
            {
                Id = "prod-1",
                DisplayName = "Prod",
                EnvironmentKind = "production",
                ServerBaseUri = new Uri("https://gis.customer.example/")
            }
        ]));
        if (options.ServerVersion is not null)
        {
            services.AddSingleton<IConsoleServerVersionClient>(new FixedVersionClient(options.ServerVersion));
        }

        services.AddHttpClient(SupportPortalBff.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => options.Upstream);
        services.AddSingleton<IConsoleSupportPortalClient, LegacySupportPortalClient>();
        return services.BuildServiceProvider();
    }

    private sealed record ProviderOptions
    {
        public string? OperatorKey { get; init; }

        public string? BaseUrl { get; init; }

        public string? ApiKey { get; init; }

        public string? ServerVersion { get; init; }

        public required StubUpstreamHandler Upstream { get; init; }
    }

    private sealed class FixedOperatorContext(string? key) : IConsoleOperatorContext
    {
        public string CurrentOperatorKey => key ?? ConsoleOperatorContext.AnonymousKey;

        public bool HasOperator => !string.IsNullOrWhiteSpace(key);

        public string RequireOperatorKey() => key ?? throw new ConsoleOperatorContextUnresolvedException();
    }

    private sealed class FixedVersionClient(string version) : IConsoleServerVersionClient
    {
        public Task<OperateSectionResult<ServerVersionInfo>> GetServerVersionAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(OperateSectionResult<ServerVersionInfo>.Allowed(
                new ServerVersionInfo(version, "abc1234", "2026.1.0", "linux", "net11.0", DateTimeOffset.UtcNow)));
    }

    private sealed class StubUpstreamHandler(string responseJson) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        public string? LastAuthorizationScheme { get; private set; }

        public string? LastAuthorizationParameter { get; private set; }

        public string? LastRequestBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            LastAuthorizationScheme = request.Headers.Authorization?.Scheme;
            LastAuthorizationParameter = request.Headers.Authorization?.Parameter;
            LastRequestBody = request.Content is null
                ? null
                : await request.Content.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
            };
        }
    }
}
