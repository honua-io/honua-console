using System.Net;

namespace Honua.Console.IntegrationTests;

internal static class PublicationChangeAnswers
{
    public const string MissingLayer = "Dependency 'Layer' '12' was not found in the Metadata v2 graph.";

    public const string Maintenance = "The database is under maintenance";

    public static readonly string[] Lost = ["timeout", "unreachable", "408", "500", "502", "503", "504", "broken body", "empty body", "no route", "null route"];

    private static readonly string[] TextsOfAFailedRequest = ["try again", "could not complete", "could not be reached"];

    public static void AssertDoesNotInviteARepeat(string text) =>
        Assert.All(TextsOfAFailedRequest, failed => Assert.DoesNotContain(failed, text, StringComparison.OrdinalIgnoreCase));

    public static HttpResponseMessage RefuseForAMissingLayer() =>
        FakePublicationServer.Json(new { title = "Conflict", detail = MissingLayer }, HttpStatusCode.Conflict);

    public static HttpResponseMessage BeUnavailableWithAReason() =>
        FakePublicationServer.Json(new { title = "Service Unavailable", detail = Maintenance }, HttpStatusCode.ServiceUnavailable);

    public static HttpResponseMessage Lose(string kind) => kind switch
    {
        "timeout" => throw new TaskCanceledException("The request timed out."),
        "unreachable" => throw new HttpRequestException("The connection was closed."),
        "broken body" => Succeed("{\"route\":"),
        "empty body" => Succeed(string.Empty),
        "no route" => Succeed("{}"),
        "null route" => Succeed("{\"route\":null}"),
        _ => new((HttpStatusCode)int.Parse(kind, System.Globalization.CultureInfo.InvariantCulture)) { Content = new StringContent("<html></html>") }
    };

    private static HttpResponseMessage Succeed(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };
}
