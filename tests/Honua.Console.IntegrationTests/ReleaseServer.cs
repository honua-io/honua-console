using System.Net;
using System.Text;
using System.Text.Json;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.IntegrationTests;

// Answers with one page of releases, as the server does, and with no operation for any of them.
internal sealed class ReleaseServer(int releases) : HttpMessageHandler
{
    private const int PageSize = 50;

    public static IConsoleGitOpsReleaseClient Client(int releases)
    {
        var profile = new ConsoleEnvironmentProfile { Id = "live", ServerBaseUri = new Uri("https://server.example") };
        return new HttpConsoleGitOpsReleaseClient(
            new HttpClient(new ReleaseServer(releases)),
            new InMemoryConsoleEnvironmentProfileStore([profile], activeProfileId: profile.Id));
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.AbsolutePath;
        object? body = path.EndsWith("/release-packages", StringComparison.Ordinal)
            ? new { items = Enumerable.Range(1, releases).Select(Package), count = releases, limit = PageSize, offset = 0 }
            : path.EndsWith("/operation", StringComparison.Ordinal) || path.EndsWith("/gitops-manifest", StringComparison.Ordinal)
                ? null
                : Package(1);
        return Task.FromResult(body is null
            ? new HttpResponseMessage(HttpStatusCode.NotFound)
            : new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"),
            });
    }

    private static object Package(int number) => new
    {
        packageId = new Guid(number, 0, 0, new byte[8]),
        title = $"Release {number}",
        sourceEnvironment = "staging",
        sourceRevision = number,
        targetEnvironments = new[] { "prod" },
        status = "staged",
    };
}
