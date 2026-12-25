using System.Net;
using System.Text;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.IntegrationTests;

// Answers the preflight until it is made unreadable, and the converge request with the given body, or with none at all.
internal sealed class ConvergeServer(string? convergeAnswer) : HttpMessageHandler
{
    private const string SkewedRelease = """
        {"status":"ready","platformRelease":{"releaseDeclared":true,"isCoVersioned":false,"skewedIds":["worker-2"]}}
        """;

    public bool IsPreflightReadable { get; set; } = true;

    public TaskCompletionSource? HeldPreflight { get; set; }

    public IConsoleDeployOperationsClient Client()
    {
        var profile = new ConsoleEnvironmentProfile { Id = "live", ServerBaseUri = new Uri("https://server.example") };
        return new HttpConsoleDeployOperationsClient(
            new HttpClient(this), new InMemoryConsoleEnvironmentProfileStore([profile], activeProfileId: profile.Id));
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        await Task.Yield();
        if (request.Method == HttpMethod.Post)
        {
            return Answer(convergeAnswer);
        }

        if (HeldPreflight is { } held)
        {
            await held.Task;
        }

        return Answer(IsPreflightReadable ? SkewedRelease : null);
    }

    private static HttpResponseMessage Answer(string? json) => json is null
        ? new(HttpStatusCode.BadGateway)
        : new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
}
