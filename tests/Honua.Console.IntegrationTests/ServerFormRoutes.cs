using System.Net;
using System.Text.RegularExpressions;

namespace Honua.Console.IntegrationTests;

// The form routes in honua-server's own API reference, vendored under contracts/honua-server.
internal static partial class ServerFormRoutes
{
    private static readonly (string Method, string Path, string[] Query)[] Routes = Read();

    // A word of the server's own paths in the place of a parameter means that the parameter was left out.
    private static readonly string ParameterValue =
        $"(?!({string.Join('|', Routes.SelectMany(route => route.Path.Split('/')).Where(part => part.Length > 0 && part[0] != '{').Distinct())})(/|$))[^/]+";

    internal static bool Maps(HttpRequestMessage request)
    {
        var path = request.RequestUri!.AbsolutePath;
        return Routes.Any(route => route.Method == request.Method.Method
            && Regex.IsMatch(path, $"^{RouteParameter().Replace(route.Path, _ => ParameterValue)}$")
            && route.Query.All(name => HasQueryValue(request.RequestUri, name)));
    }

    private static bool HasQueryValue(Uri address, string name) =>
        address.Query.TrimStart('?').Split('&').Any(pair => pair.StartsWith($"{name}=", StringComparison.Ordinal) && pair.Length > name.Length + 1);

    private static (string, string, string[])[] Read()
    {
        var reference = File.ReadAllText(Path.Combine(RepositoryRoot(), "contracts", "honua-server", "forms-admin-api.md"));
        return RouteRow().Matches(reference)
            .Select(row => (
                row.Groups["method"].Value,
                row.Groups["path"].Value,
                row.Groups["query"].Value.Split('&', StringSplitOptions.RemoveEmptyEntries).Select(pair => pair.Split('=')[0]).ToArray()))
            .ToArray();
    }

    private static string RepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Honua.Console.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new DirectoryNotFoundException("Unable to locate the Honua Console repository root.");
    }

    [GeneratedRegex(@"^\| (?<method>[A-Z]+) \| `(?<path>[^`?]+)(\?(?<query>[^`]+))?` \|", RegexOptions.Multiline)]
    private static partial Regex RouteRow();

    [GeneratedRegex(@"\{[^}]+\}")]
    private static partial Regex RouteParameter();
}

// Answers only what the server maps; every other request gets the server's 404.
internal sealed class ServerFormRoutesHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
{
    public HttpMethod? Method { get; private set; }

    public string? PathAndQuery { get; private set; }

    public string? ContentType { get; private set; }

    public string Body { get; private set; } = string.Empty;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Method = request.Method;
        PathAndQuery = request.RequestUri!.PathAndQuery;
        ContentType = request.Content?.Headers.ContentType?.MediaType;
        Body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
        return ServerFormRoutes.Maps(request) ? respond(request) : new HttpResponseMessage(HttpStatusCode.NotFound);
    }
}
