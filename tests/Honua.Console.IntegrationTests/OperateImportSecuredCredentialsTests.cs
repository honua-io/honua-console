using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed class OperateImportSecuredCredentialsTests
{
    [Fact]
    public void CredentialNote_DescribesEncryptedServerJobStorageAndOAuthDiscoveryLimit()
    {
        using var fixture = new SecuredImportFixture();
        var defaultNote = fixture.Page.Find("[data-auth-note]").TextContent;

        Assert.Contains("held encrypted by the server for the job only", defaultNote, StringComparison.Ordinal);
        Assert.Contains("Console does not store them", defaultNote, StringComparison.Ordinal);
        Assert.DoesNotContain("used only for this discovery request", defaultNote, StringComparison.Ordinal);

        fixture.Page.Find("[data-auth-mode]").Change("oauth");
        var oauthNote = fixture.Page.Find("[data-auth-note]").TextContent;
        Assert.Contains("discovery only", oauthNote, StringComparison.Ordinal);
        Assert.Contains("Token / API key, HTTP Basic, or GeoServices token", oauthNote, StringComparison.Ordinal);
    }

    [Fact]
    public void ArcGisTokenSource_DiscoversAndQueuesWithTokenUrlAndReferer()
    {
        using var fixture = new SecuredImportFixture();
        fixture.Page.Find("input[placeholder^='https://']").Input("https://source.example/arcgis/rest/services/Secured/FeatureServer");
        fixture.Page.Find("[data-auth-mode]").Change("arcgis-token");
        fixture.Page.Find("input[aria-label='Username']").Input("gis-editor");
        fixture.Page.Find("input[aria-label='Password']").Input("secret-pass");
        fixture.Page.Find("input[aria-label='Token URL']").Input("https://source.example/portal/sharing/rest/generateToken");
        fixture.Page.Find("input[aria-label='Referer']").Input("https://console.example");

        fixture.Discover();
        fixture.SelectFirstLayer();
        fixture.Import();

        var discoverCreds = Assert.Single(fixture.DiscoverRequests).GetProperty("credentials");
        Assert.Equal("arcgis-token", discoverCreds.GetProperty("mode").GetString());
        Assert.Equal("gis-editor", discoverCreds.GetProperty("username").GetString());
        Assert.Equal("secret-pass", discoverCreds.GetProperty("password").GetString());
        Assert.Equal("https://source.example/portal/sharing/rest/generateToken", discoverCreds.GetProperty("tokenUrl").GetString());
        Assert.Equal("https://console.example", discoverCreds.GetProperty("referer").GetString());

        var startCreds = Assert.Single(fixture.StartRequests).GetProperty("credentials");
        Assert.Equal("arcgis-token", startCreds.GetProperty("mode").GetString());
        Assert.Equal("gis-editor", startCreds.GetProperty("username").GetString());
        Assert.Equal("secret-pass", startCreds.GetProperty("password").GetString());
        Assert.Equal("https://source.example/portal/sharing/rest/generateToken", startCreds.GetProperty("tokenUrl").GetString());
        Assert.Equal("https://console.example", startCreds.GetProperty("referer").GetString());
        Assert.Contains("Queued", fixture.Page.Find("[data-import-job]").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void TokenSource_DiscoversAndQueuesWithAccessToken()
    {
        using var fixture = new SecuredImportFixture();
        fixture.Page.Find("input[placeholder^='https://']").Input("https://source.example/arcgis/rest/services/Secured/FeatureServer");
        fixture.Page.Find("[data-auth-mode]").Change("token");
        fixture.Page.Find("input[aria-label='Token']").Input("bearer-token-value");

        fixture.Discover();
        fixture.SelectFirstLayer();
        fixture.Import();

        var startCreds = Assert.Single(fixture.StartRequests).GetProperty("credentials");
        Assert.Equal("token", startCreds.GetProperty("mode").GetString());
        Assert.Equal("bearer-token-value", startCreds.GetProperty("accessToken").GetString());
    }

    [Fact]
    public void OAuthClientCredentials_DiscoversButRefusesQueueingWithGuidance()
    {
        using var fixture = new SecuredImportFixture();
        fixture.Page.Find("input[placeholder^='https://']").Input("https://source.example/arcgis/rest/services/Secured/FeatureServer");
        fixture.Page.Find("[data-auth-mode]").Change("oauth");
        fixture.Page.Find("input[aria-label='Token URL']").Input("https://auth.example/oauth2/token");
        fixture.Page.Find("input[aria-label='Client id']").Input("client-1");
        fixture.Page.Find("input[aria-label='Client secret']").Input("secret-1");

        fixture.Discover();
        fixture.SelectFirstLayer();
        fixture.Import();

        Assert.Single(fixture.DiscoverRequests);
        Assert.Empty(fixture.StartRequests);
        var error = fixture.Page.Find("[data-import-error]").TextContent;
        Assert.Contains("OAuth client credentials work for discovery only", error, StringComparison.Ordinal);
    }

    private sealed class SecuredImportFixture : IDisposable
    {
        private readonly BunitContext _context = new BunitContext().AddConsoleNotifications();
        private readonly HttpClient _http;
        private readonly HonuaAdminOperateHttpClient _client;

        public SecuredImportFixture()
        {
            _context.JSInterop.SetupModule(Honua.Console.Shell.Components.ConsoleOverlayFocusTrap.ModulePath).Mode = JSRuntimeMode.Loose;
            var address = new Uri("https://server.example/");
            _http = new HttpClient(new CaptureHandler(DiscoverRequests, StartRequests)) { BaseAddress = address };
            _client = new HonuaAdminOperateHttpClient(_http, new HonuaAdminOperateClientOptions(address, "test-key"));
            _context.Services.AddSingleton<IConsoleServiceImportOperation>(new HonuaServerConsoleServiceImportOperation(_client));
            Page = _context.Render<OperateImportServicePage>();
        }

        public List<JsonElement> DiscoverRequests { get; } = [];
        public List<JsonElement> StartRequests { get; } = [];
        public IRenderedComponent<OperateImportServicePage> Page { get; }

        public void Discover()
        {
            Page.Find("button.console-button").Click();
            Page.WaitForAssertion(() => Assert.Single(Page.FindAll("[data-layer-checkbox]")));
        }

        public void SelectFirstLayer() => Page.Find("[data-layer-checkbox]").Change(true);

        public void Import() => Page.Find("[data-import-selected]").Click();

        public void Dispose()
        {
            _context.Dispose();
            _client.Dispose();
            _http.Dispose();
        }
    }

    private sealed class CaptureHandler(List<JsonElement> discoverRequests, List<JsonElement> startRequests) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath == "/api/v1/admin/external-services/discover")
            {
                using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
                discoverRequests.Add(body.RootElement.Clone());
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new
                    {
                        serviceName = "Secured",
                        serviceType = "FeatureServer",
                        normalizedUrl = "https://source.example/arcgis/rest/services/Secured/FeatureServer",
                        candidates = new[] { new { layerId = 0, name = "Parcels" } },
                    }),
                };
            }

            if (request.RequestUri.AbsolutePath == "/api/v1/admin/import/geoservices/start")
            {
                using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
                startRequests.Add(body.RootElement.Clone());
                return new HttpResponseMessage(HttpStatusCode.Accepted)
                {
                    Content = JsonContent.Create(new { jobId = $"job-{startRequests.Count}", status = 1 }),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { jobId = "job-1", status = 1 }),
            };
        }
    }
}
