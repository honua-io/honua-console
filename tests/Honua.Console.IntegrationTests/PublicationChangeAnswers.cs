using System.Net;

namespace Honua.Console.IntegrationTests;

internal static class PublicationChangeAnswers
{
    public const string MissingLayer = "Dependency 'Layer' '12' was not found in the Metadata v2 graph.";

    public static readonly string[] Lost = ["timeout", "unreachable", "500", "502", "503", "504", "broken body"];

    public static HttpResponseMessage RefuseForAMissingLayer() =>
        FakePublicationServer.Json(new { title = "Conflict", detail = MissingLayer }, HttpStatusCode.Conflict);

    public static HttpResponseMessage Lose(string kind) => kind switch
    {
        "timeout" => throw new TaskCanceledException("The request timed out."),
        "unreachable" => throw new HttpRequestException("The connection was closed."),
        "broken body" => new(HttpStatusCode.OK) { Content = new StringContent("{\"route\":", System.Text.Encoding.UTF8, "application/json") },
        _ => new((HttpStatusCode)int.Parse(kind, System.Globalization.CultureInfo.InvariantCulture)) { Content = new StringContent("<html></html>") }
    };
}
