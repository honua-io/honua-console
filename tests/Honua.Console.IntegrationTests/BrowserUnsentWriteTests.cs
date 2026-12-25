using System.Security.Claims;
using Honua.Console.Contracts;
using Honua.Console.Shell.Services;
using Honua.Console.Web.Runtime;

namespace Honua.Console.IntegrationTests;

public sealed class BrowserUnsentWriteTests
{
    private const string NotSent = "The request was not sent. The Console session changed. Refresh before making another request.";
    private static readonly Uri Api = new("https://console.example/");

    [Fact]
    public async Task ALayerPublishAfterANewSignInIsNotSent()
    {
        using var browser = new Browser();
        var operation = new HonuaServerServiceLayerPublishOperation(browser.Client, browser);

        var result = await operation.PublishAsync(new()
        {
            ConnectionId = "main",
            Schema = "public",
            Table = "parcels",
            LayerName = "Parcels",
            ServiceName = "city",
            AuthorityBinding = await browser.SignInAsync(),
        });

        Assert.Equal(NotSent, result.Detail);
        Assert.Equal(0, browser.Requests);
    }

    [Fact]
    public async Task AFileImportAfterANewSignInIsNotSent()
    {
        using var browser = new Browser();
        var operation = new HonuaServerConsoleFileImportOperation(browser.Client, browser);

        var result = await operation.ImportAsync(new()
        {
            FileContent = [1],
            FileName = "parcels.geojson",
            TableName = "parcels",
            AuthorityBinding = await browser.SignInAsync(),
        });

        Assert.Equal(NotSent, result.Detail);
        Assert.False(result.RequiresReconciliation);
        Assert.Equal(0, browser.Requests);
    }

    // The person signs in again right after the operation checked the session, so only the transport can notice it.
    private sealed class Browser : HttpMessageHandler, IConsoleAuthorityBindingValidator
    {
        private readonly ConsoleBrowserSession _session = new();
        private readonly BrowserAuthorityBindingValidator _authority;

        public Browser()
        {
            _authority = new(_session, Api);
            Client = new(
                new HttpClient(new BrowserApiHandler(new(Api, Api), _session, BrowserApiAccess.Authenticated) { InnerHandler = this }) { BaseAddress = Api },
                new HonuaAdminOperateClientOptions(Api));
        }

        public HonuaAdminOperateHttpClient Client { get; }

        public int Requests { get; private set; }

        public async Task<string> SignInAsync()
        {
            SignIn();
            return (await _authority.CaptureAsync())!;
        }

        public async Task<bool> IsCurrentAsync(string binding, CancellationToken cancellationToken = default)
        {
            var isCurrent = await _authority.IsCurrentAsync(binding, cancellationToken);
            SignIn();
            return isCurrent;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests++;
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.InternalServerError));
        }

        private void SignIn() => _session.Set(
            new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "operator")], "test")),
            new ConsoleSessionCredentials(CsrfToken: "issued"));
    }
}
