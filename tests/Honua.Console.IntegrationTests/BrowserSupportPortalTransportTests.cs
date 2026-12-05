using System.Net;
using System.Security.Claims;
using System.Text;
using Honua.Console.Contracts;
using Honua.Console.Shell.Services;
using Honua.Console.Web.Runtime;

namespace Honua.Console.IntegrationTests;

public sealed class BrowserSupportPortalTransportTests
{
    private static readonly Uri Api = new("https://honua.example/api-root/");
    private static readonly Uri App = new("https://honua.example/console/");
    private static readonly Uri SameOriginSupport = new("https://honua.example/");
    private static readonly Uri CrossOriginSupport = new("https://support-bff.honua.example/");

    [Fact]
    public void RuntimeConfigurationResolvesOptionalSupportPortalBaseUriAndEnforcesConnectPolicy()
    {
        Assert.Null(new ConsoleRuntimeConfiguration().ResolveSupportPortalBaseUri(App));
        Assert.Equal(SameOriginSupport, new ConsoleRuntimeConfiguration { SupportPortalBffBaseUrl = "/" }.ResolveSupportPortalBaseUri(App));
        Assert.Equal(CrossOriginSupport, new ConsoleRuntimeConfiguration { SupportPortalBffBaseUrl = "https://support-bff.honua.example" }.ResolveSupportPortalBaseUri(App));
        Assert.Equal(new Uri("http://127.0.0.1:8088/"), new ConsoleRuntimeConfiguration { SupportPortalBffBaseUrl = "http://127.0.0.1:8088" }.ResolveSupportPortalBaseUri(App));

        Assert.Throws<InvalidOperationException>(() => new ConsoleRuntimeConfiguration { SupportPortalBffBaseUrl = "" }.ResolveSupportPortalBaseUri(App));
        Assert.Throws<InvalidOperationException>(() => new ConsoleRuntimeConfiguration { SupportPortalBffBaseUrl = "https://user:secret@support.honua.example/" }.ResolveSupportPortalBaseUri(App));
        Assert.Throws<InvalidOperationException>(() => new ConsoleRuntimeConfiguration { SupportPortalBffBaseUrl = "http://10.1.2.3:8088/" }.ResolveSupportPortalBaseUri(App));
        Assert.Throws<InvalidOperationException>(() => new ConsoleRuntimeConfiguration { SupportPortalBffBaseUrl = "http://[::1]:8088/" }.ResolveSupportPortalBaseUri(App));
    }

    [Fact]
    public async Task SameOriginSupportMutationSendsCsrfAndOmitsClientApiKey()
    {
        var session = new ConsoleBrowserSession();
        session.Set(Principal(), new ConsoleSessionCredentials(CsrfToken: "csrf-support-token"));
        var recorder = new StubSupportHandler(HttpStatusCode.OK, """{"ticketId":"t-1","revokedCount":1}""");
        using var http = CreateBrowserClient(session, recorder, SameOriginSupport);
        var portal = new HttpConsoleSupportPortalClient(http, SameOriginSupport);

        var result = await portal.RevokeAccessAsync("t-1", "Done");

        Assert.True(result.IsAllowed);
        Assert.Equal("t-1", result.Value?.TicketId);
        Assert.NotNull(recorder.LastRequest);
        Assert.Equal(new Uri("https://honua.example/api/support/tickets/t-1/revoke-access"), recorder.LastRequest!.RequestUri);
        Assert.Equal("csrf-support-token", Assert.Single(recorder.LastRequest.Headers.GetValues("X-Honua-CSRF")));
        Assert.Null(recorder.LastRequest.Headers.Authorization);
        Assert.False(recorder.LastRequest.Headers.Contains("X-API-Key"));
    }

    [Fact]
    public async Task CrossOriginSupportReadAttachesOperatorBearerToken()
    {
        var session = new ConsoleBrowserSession();
        session.Set(Principal(), new ConsoleSessionCredentials(AccessToken: "op-bearer-123", ExpiresAt: DateTimeOffset.UtcNow.AddMinutes(5)));
        var recorder = new StubSupportHandler(HttpStatusCode.OK, """{"advisories":[]}""");
        using var http = CreateBrowserClient(session, recorder, CrossOriginSupport);
        var portal = new HttpConsoleSupportPortalClient(http, CrossOriginSupport);

        var result = await portal.ListAdvisoriesAsync();

        Assert.True(result.IsAllowed);
        Assert.NotNull(recorder.LastRequest);
        Assert.Equal("Bearer", recorder.LastRequest!.Headers.Authorization?.Scheme);
        Assert.Equal("op-bearer-123", recorder.LastRequest.Headers.Authorization?.Parameter);
        Assert.False(recorder.LastRequest.Headers.Contains("X-Honua-CSRF"));
    }

    [Fact]
    public async Task UnauthenticatedBrowserSessionReturnsForbiddenWithoutNetworkCall()
    {
        var session = new ConsoleBrowserSession();
        var recorder = new StubSupportHandler(HttpStatusCode.OK, "[]");
        using var http = CreateBrowserClient(session, recorder, SameOriginSupport);
        var portal = new HttpConsoleSupportPortalClient(http, SameOriginSupport);

        var result = await portal.ListTicketsAsync();

        Assert.Equal(OperateSectionStatus.Forbidden, result.Status);
        Assert.Equal(0, recorder.Calls);
    }

    [Fact]
    public async Task SupportPortalHandlerRejectsRequestsOutsideConfiguredOrigin()
    {
        var session = new ConsoleBrowserSession();
        session.Set(Principal(), new ConsoleSessionCredentials(AccessToken: "op-bearer-123", ExpiresAt: DateTimeOffset.UtcNow.AddMinutes(5)));
        var recorder = new StubSupportHandler(HttpStatusCode.OK, "[]");
        using var http = CreateBrowserClient(session, recorder, CrossOriginSupport);

        await Assert.ThrowsAsync<HttpRequestException>(() => http.GetAsync("https://evil.example/api/support/tickets"));
        Assert.Equal(0, recorder.Calls);
    }

    private static HttpClient CreateBrowserClient(
        ConsoleBrowserSession session,
        HttpMessageHandler inner,
        Uri supportOrigin)
    {
        var origins = new BrowserApiOrigins(Api, App) { SupportPortal = supportOrigin };
        return new HttpClient(new BrowserApiHandler(origins, session, BrowserApiAccess.SupportPortal)
        {
            InnerHandler = inner
        })
        {
            BaseAddress = supportOrigin
        };
    }

    private static ClaimsPrincipal Principal() => new(new ClaimsIdentity(
        [new Claim(ClaimTypes.NameIdentifier, "operator-1"), new Claim(ClaimTypes.Name, "Operator")],
        "session"));

    private sealed class StubSupportHandler(HttpStatusCode statusCode, string json) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        public HttpRequestMessage? LastRequest { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            LastRequest = request;
            return Task.FromResult(new HttpResponseMessage(statusCode)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
        }
    }
}
