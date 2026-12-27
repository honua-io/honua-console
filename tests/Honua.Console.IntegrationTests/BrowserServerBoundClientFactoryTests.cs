using System.Net;
using System.Security.Claims;
using Honua.Console.Shell.Services;
using Honua.Console.Web.Runtime;

namespace Honua.Console.IntegrationTests;

public sealed class BrowserServerBoundClientFactoryTests
{
    private static readonly Uri Api = new("https://honua.example/api-root/");
    private static readonly Uri App = new("https://honua.example/console/");
    private static readonly Uri Management = new("https://manage.honua.example/api-root/");
    private static readonly Uri SupportPortal = new("https://support.honua.example/");

    [Fact]
    public void FactoryMethodsRewriteUnboundBaseUriAndApplyTimeouts()
    {
        var origins = new BrowserApiOrigins(Api, App, Management) { SupportPortal = SupportPortal };
        var factory = new BrowserServerBoundClientFactory(origins, new ConsoleBrowserSession());
        var unbound = new Uri("https://unbound.invalid/");
        var explicitBase = new Uri("https://honua.example/api-root/v2/");
        var customTimeout = TimeSpan.FromSeconds(12);

        using var serverDefault = factory.CreateServerBoundClient(unbound);
        using var publicDefault = factory.CreatePublicClient(unbound);
        using var managerDefault = factory.CreateManagerBoundClient(unbound);
        using var supportDefault = factory.CreateSupportPortalClient(unbound);

        foreach (var client in new[] { serverDefault, publicDefault, managerDefault, supportDefault })
        {
            Assert.Equal(Api, client.BaseAddress);
            Assert.Equal(TimeSpan.FromSeconds(30), client.Timeout);
        }

        using var serverCustom = factory.CreateServerBoundClient(explicitBase, customTimeout);
        using var publicCustom = factory.CreatePublicClient(explicitBase, customTimeout);
        using var managerCustom = factory.CreateManagerBoundClient(explicitBase, customTimeout);
        using var supportCustom = factory.CreateSupportPortalClient(SupportPortal, customTimeout);

        Assert.Equal(explicitBase, serverCustom.BaseAddress);
        Assert.Equal(explicitBase, publicCustom.BaseAddress);
        Assert.Equal(explicitBase, managerCustom.BaseAddress);
        Assert.Equal(SupportPortal, supportCustom.BaseAddress);

        foreach (var client in new[] { serverCustom, publicCustom, managerCustom, supportCustom })
        {
            Assert.Equal(customTimeout, client.Timeout);
        }
    }

    [Theory]
    [InlineData("https://other.example/api-root/layers")]
    [InlineData("https://honua.example/other-root/layers")]
    [InlineData("https://user:pass@honua.example/api-root/layers")]
    [InlineData("https://honua.example/api-root/layers#frag")]
    public async Task ServerBoundAndPublicClientsRejectInvalidOrCrossOriginTargetsBeforeNetwork(string target)
    {
        var origins = new BrowserApiOrigins(Api, App);
        var session = AuthenticatedSession();
        var factory = new BrowserServerBoundClientFactory(origins, session);

        using var serverClient = factory.CreateServerBoundClient(Api);
        using var publicClient = factory.CreatePublicClient(Api);

        var serverError = await Assert.ThrowsAsync<HttpRequestException>(() => serverClient.GetAsync(target));
        Assert.Equal("Console requests must target the configured Honua API.", serverError.Message);

        var publicError = await Assert.ThrowsAsync<HttpRequestException>(() => publicClient.GetAsync(target));
        Assert.Equal("Console requests must target the configured Honua API.", publicError.Message);
    }

    [Fact]
    public async Task AuthenticatedManagerAndSupportClientsRefuseUnauthenticatedSessionBeforeNetwork()
    {
        var origins = new BrowserApiOrigins(Api, App, Management) { SupportPortal = SupportPortal };
        var factory = new BrowserServerBoundClientFactory(origins, new ConsoleBrowserSession());

        using var serverClient = factory.CreateServerBoundClient(Api);
        using var managerClient = factory.CreateManagerBoundClient(Api);
        using var supportClient = factory.CreateSupportPortalClient(SupportPortal);

        var serverError = await Assert.ThrowsAsync<HttpRequestException>(() => serverClient.GetAsync("layers"));
        Assert.Equal(HttpStatusCode.Unauthorized, serverError.StatusCode);

        var managerError = await Assert.ThrowsAsync<HttpRequestException>(() => managerClient.GetAsync("layers"));
        Assert.Equal(HttpStatusCode.Unauthorized, managerError.StatusCode);

        var supportError = await Assert.ThrowsAsync<HttpRequestException>(() => supportClient.GetAsync("api/support/tickets"));
        Assert.Equal(HttpStatusCode.Unauthorized, supportError.StatusCode);
    }

    [Fact]
    public async Task SeparateManagementClientRefusesMissingTokenWithUnavailableReason()
    {
        var origins = new BrowserApiOrigins(Api, App, Management);
        var session = new ConsoleBrowserSession();
        session.Set(Principal(), new ConsoleSessionCredentials(CsrfToken: "csrf-only"));
        session.RememberManagementUnavailable(HttpStatusCode.TooManyRequests);
        var factory = new BrowserServerBoundClientFactory(origins, session);

        using var managerClient = factory.CreateManagerBoundClient(Api);

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => managerClient.GetAsync("layers"));
        Assert.Equal(HttpStatusCode.Unauthorized, error.StatusCode);
        Assert.Contains("HTTP 429", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SupportPortalClientRefusesUnconfiguredOrMismatchedTargetsBeforeNetwork()
    {
        var session = AuthenticatedSession();
        var unconfiguredFactory = new BrowserServerBoundClientFactory(new BrowserApiOrigins(Api, App), session);
        using var unconfiguredClient = unconfiguredFactory.CreateSupportPortalClient(SupportPortal);

        var unconfiguredError = await Assert.ThrowsAsync<HttpRequestException>(() => unconfiguredClient.GetAsync("api/support/tickets"));
        Assert.Equal("Support Portal requests must target the configured Support Portal BFF.", unconfiguredError.Message);

        var configuredFactory = new BrowserServerBoundClientFactory(
            new BrowserApiOrigins(Api, App) { SupportPortal = SupportPortal },
            session);
        using var configuredClient = configuredFactory.CreateSupportPortalClient(SupportPortal);

        foreach (var target in new[]
                 {
                     "https://other.example/api/support/tickets",
                     "https://user@support.honua.example/api/support/tickets",
                     "https://support.honua.example/api/support/tickets#frag"
                 })
        {
            var error = await Assert.ThrowsAsync<HttpRequestException>(() => configuredClient.GetAsync(target));
            Assert.Equal("Support Portal requests must target the configured Support Portal BFF.", error.Message);
        }
    }

    [Fact]
    public async Task CrossOriginServerBoundClientRefusesMissingBearerBeforeNetwork()
    {
        var crossOriginApp = new Uri("https://console.other.example/console/");
        var factory = new BrowserServerBoundClientFactory(
            new BrowserApiOrigins(Api, crossOriginApp),
            AuthenticatedSession());

        using var serverClient = factory.CreateServerBoundClient(Api);

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => serverClient.GetAsync("layers"));
        Assert.Equal(HttpStatusCode.Unauthorized, error.StatusCode);
        Assert.Equal("Cross-origin Console access requires an operator bearer token.", error.Message);
    }

    [Fact]
    public async Task SameOriginServerBoundMutationRefusesMissingCsrfBeforeNetwork()
    {
        var factory = new BrowserServerBoundClientFactory(
            new BrowserApiOrigins(Api, App),
            AuthenticatedSession());

        using var serverClient = factory.CreateServerBoundClient(Api);

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => serverClient.PostAsync("layers", null));
        Assert.Equal("The API has not issued a CSRF token. Sign in again before making changes.", error.Message);
    }

    [Fact]
    public async Task CrossOriginServerBoundClientAllowsBearerWithoutExpiry()
    {
        var crossOriginApp = new Uri("https://console.other.example/console/");
        var session = new ConsoleBrowserSession();
        session.Set(Principal(), new ConsoleSessionCredentials(AccessToken: "operator-token", ExpiresAt: null));
        var recorder = new BrowserApiTransportTests.RecordingHandler();
        using var serverClient = BrowserApiTransportTests.Client(
            session,
            recorder,
            new BrowserApiOrigins(Api, crossOriginApp));

        using var response = await serverClient.GetAsync("layers");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("operator-token", recorder.Authorization);
    }

    private static ClaimsPrincipal Principal() => new(new ClaimsIdentity(
        [new Claim(ClaimTypes.NameIdentifier, "operator-1")],
        authenticationType: "console-test"));

    private static ConsoleBrowserSession AuthenticatedSession()
    {
        var session = new ConsoleBrowserSession();
        session.Set(Principal());
        return session;
    }
}
