using System.Net;
using System.Text;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.Shell.Tests;

// A server whose health, history and resilience answers carry the given error rate members.
internal sealed class ErrorRateAnswers(string errorRate)
{
    public const string Null = "\"errorRate\": null,";

    public const string Missing = "";

    public const string Zero = "\"errorRate\": 0,";

    public double P95Ms { get; init; } = 120;

    public long Requests { get; init; } = 3;

    public long Errors { get; init; }

    // On one line, as a live update carries it.
    public string Snapshot => $$"""
        { "generatedAt": "2026-06-06T10:00:00Z", "overallStatus": "Healthy", "servingLatency": { "windowSeconds": 300, "protocols": [ { "protocol": "OGC", "requestCount": {{Requests}}, "errorCount": {{Errors}}, {{errorRate}} "p95Ms": {{P95Ms}} } ] }, "database": { "activeConnections": 5, "cacheHitRatio": 0.91, {{errorRate}} "connectionAcquisitionTimeouts": 0 } }
        """;

    private string History => $$"""
        { "resolution": "1m", "from": "2026-06-06T09:00:00Z", "to": "2026-06-06T10:00:00Z",
          "latency": [ { "protocol": "OGC", "points": [
            { "bucketStart": "2026-06-06T09:53:00Z", "errorRate": 0.002, "p95Ms": 100 },
            { "bucketStart": "2026-06-06T09:54:00Z", {{errorRate}} "p95Ms": 110 },
            { "bucketStart": "2026-06-06T09:55:00Z", "errorRate": 0.004, "p95Ms": 120 } ] },
            { "protocol": "GeoServices", "points": [ { "bucketStart": "2026-06-06T09:54:00Z", {{errorRate}} "p95Ms": 110 } ] } ],
          "vitals": [ { "bucketStart": "2026-06-06T09:54:00Z", {{errorRate}} "overallStatus": "Healthy" } ] }
        """;

    private string Resilience => $$"""
        { "resilience": { "circuitBreakerEnabled": true, {{errorRate}} "errorRatePercentage": null, "queryFailures": 7 }, "timestamp": "2026-06-06T10:00:00Z" }
        """;

    public HttpConsoleOpsHealthClient HealthClient() => new(Http(), Profiles());

    public HttpConsoleMonitoringMetricsClient MetricsClient() => new(Http(), Profiles());

    public static InMemoryConsoleEnvironmentProfileStore Profiles() => new(
        [new ConsoleEnvironmentProfile { Id = "live", ServerBaseUri = new Uri("https://server.example/") }], activeProfileId: "live");

    private HttpClient Http() => new(new DelegateHttpHandler((request, _) => Task.FromResult(Answer(request.RequestUri!.AbsolutePath))));

    private HttpResponseMessage Answer(string path) => path switch
    {
        _ when path.EndsWith("/ops-health", StringComparison.Ordinal) => Json(Snapshot),
        _ when path.EndsWith("/ops-health/history", StringComparison.Ordinal) => Json(History),
        _ when path.EndsWith("/database-resilience", StringComparison.Ordinal) => Json(Resilience),
        _ => new HttpResponseMessage(HttpStatusCode.NotFound),
    };

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
}
