using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Honua.Console.Contracts;

namespace Honua.Console.IntegrationTests;

// Serves one publication whose live version was reached by a rollback, and records what a republish sends.
internal sealed class ContentPublicationRoundTrip : HttpMessageHandler
{
    public const string PublicationId = "11111111-1111-1111-1111-111111111111";
    public const string LiveTitle = "Q3 overview, final";
    public const string LiveEtag = "route-etag-7";

    // Members that identify a version or the run that published it. The server writes new ones for each version.
    private static readonly string[] OwnedByOneVersion =
    [
        "publicationId", "versionId", "revision", "kind", "routeSlug", "routePath", "policy",
        "createdBy", "createdAt", "jobId", "operationId", "correlationId", "auditRef"
    ];

    private readonly JsonObject _live;

    public ContentPublicationRoundTrip(JsonObject live) => _live = live;

    public JsonObject? Document { get; init; }

    public HttpStatusCode VersionStatus { get; init; } = HttpStatusCode.OK;

    public JsonObject? SentRepublish { get; private set; }

    public static JsonObject LiveVersion(string kind) => JsonNode.Parse($$"""
        {
          "publicationId": "{{PublicationId}}", "versionId": "live-version", "revision": 3, "kind": "{{kind}}",
          "routeSlug": "q3-overview", "routePath": "/api/v1/published/q3-overview", "title": "{{LiveTitle}}",
          "sourceContentId": "content-1", "sourcePackageId": "package-1", "contentHash": "9f86d081884c7d65",
          "contentVersionId": "content-version-4", "sourceMetadataRevision": 12, "sourceMetadataEtag": "metadata-etag",
          "appManifestId": "manifest-1", "appBundleArtifactId": "bundle-1",
          "defaultViewBbox": { "crs": "EPSG:3857", "minX": -17620000.25, "minY": 2140000.5, "maxX": -17500000, "maxY": 2470000.75 },
          "policy": { "visibility": "organization" },
          "dependencies": [
            { "kind": "layer", "refId": "parcels", "revision": 5, "etag": "layer-etag", "label": "Parcels" },
            { "kind": "report", "refId": "q2-overview" }
          ],
          "provenance": [ { "kind": "process", "refId": "run-9", "rel": "generatedBy" } ],
          "jobId": "job-1", "operationId": "operation-1", "correlationId": "correlation-1", "auditRef": "audit-1",
          "createdBy": "ops@honua.test", "createdAt": "2026-10-01T08:00:00+00:00"
        }
        """)!.AsObject();

    public static JsonObject ExpectedRepublish(JsonObject live, string title, params string[] replaced)
    {
        var expected = live.DeepClone().AsObject();
        foreach (var name in OwnedByOneVersion.Concat(replaced))
        {
            expected.Remove(name);
        }

        expected["title"] = title;
        expected["expectedEtag"] = LiveEtag;
        return expected;
    }

    public HonuaContentPublicationHttpClient CreateClient()
    {
        var address = new Uri("https://honua.test");
        return new HonuaContentPublicationHttpClient(
            new HttpClient(this) { BaseAddress = address },
            new HonuaContentPublicationClientOptions(address));
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.AbsolutePath;
        if (path.EndsWith("/republish", StringComparison.Ordinal))
        {
            SentRepublish = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!.AsObject();
            return Json(Detail());
        }

        if (path.EndsWith("/document", StringComparison.Ordinal))
        {
            return Json(new JsonObject { ["versionId"] = "live-version", ["contentPayload"] = Document!.ToJsonString() });
        }

        return path.EndsWith("/versions/live-version", StringComparison.Ordinal)
            ? Json(_live.DeepClone(), VersionStatus)
            : Json(Detail());
    }

    private JsonObject Detail()
    {
        var newest = _live.DeepClone().AsObject();
        newest["versionId"] = "newest-version";
        newest["revision"] = 4;
        newest["title"] = "Rolled back";
        newest["dependencies"] = new JsonArray();
        newest.Remove("defaultViewBbox");
        newest.Remove("sourceContentId");
        return new JsonObject
        {
            ["route"] = new JsonObject
            {
                ["publicationId"] = PublicationId,
                ["kind"] = (string?)_live["kind"],
                ["activeVersionId"] = "live-version",
                ["activeRevision"] = 3,
                ["policy"] = new JsonObject { ["visibility"] = "organization" },
                ["etag"] = LiveEtag
            },
            ["versions"] = new JsonArray(newest, _live.DeepClone())
        };
    }

    private static HttpResponseMessage Json(JsonNode body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
}
