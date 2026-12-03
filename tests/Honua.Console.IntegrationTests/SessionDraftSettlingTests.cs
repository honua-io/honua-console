using System.Net;
using Honua.Console.Web.Runtime;
using static Honua.Console.IntegrationTests.BrowserApiTransportTests;

namespace Honua.Console.IntegrationTests;

public sealed class SessionDraftSettlingTests
{
    [Theory]
    [InlineData("POST", HttpStatusCode.Created, 1)]
    [InlineData("PUT", HttpStatusCode.OK, 1)]
    [InlineData("DELETE", HttpStatusCode.NoContent, 1)]
    [InlineData("GET", HttpStatusCode.OK, 0)]
    [InlineData("POST", HttpStatusCode.BadRequest, 0)]
    [InlineData("PUT", HttpStatusCode.Conflict, 0)]
    public async Task OnlyAWriteTheServerAcceptedSettlesTheOperatorsWork(string method, HttpStatusCode status, int settled)
    {
        var session = new ConsoleBrowserSession();
        session.Set(Principal(), new ConsoleSessionCredentials(AccessToken: "operator-token", ExpiresAt: DateTimeOffset.UtcNow.AddMinutes(5)));
        var count = 0;
        session.WorkSettled += () => count++;
        using var client = new HttpClient(new BrowserApiHandler(new(Api, new Uri("https://other.example/console/")), session, BrowserApiAccess.Authenticated)
        {
            InnerHandler = new StatusHandler(status)
        })
        { BaseAddress = Api };

        using var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), "layers"));

        Assert.Equal(settled, count);
    }

    private sealed class StatusHandler(HttpStatusCode status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(status));
    }
}
