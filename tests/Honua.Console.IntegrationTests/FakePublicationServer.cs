using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Honua.Console.IntegrationTests;

internal sealed class FakePublicationServer : HttpMessageHandler
{
    public const string PublicationId = "pub-report-1";

    public const string SavedReport = """
        {"format":"honua.report-document.v1","title":"Public works overview","description":"Monthly","narrative":"Context for the month.",
        "bindings":[{"alias":"incidents","contentRef":"content:incidents","versionPin":"v3","refreshSeconds":60}],
        "panels":[
        {"title":"By district","kind":"chart","bindingAlias":"incidents","width":2,"chartSpec":{"$schema":"https://vega.github.io/schema/vega-lite/v6.json","mark":"bar","data":{"values":[{"id":9007199254740993}]}}},
        {"title":"Rows","kind":"table","bindingAlias":"incidents","columns":["id","district"]}],
        "theme":{"accent":"teal"}}
        """;

    private int _generation = 1;

    public string? Document { get; set; } = SavedReport;

    public HttpStatusCode DocumentStatus { get; set; } = HttpStatusCode.OK;

    // The published route serves a private report only to the administrator who published it.
    public HttpStatusCode ReaderStatus { get; set; } = HttpStatusCode.OK;

    public bool ListsActiveVersion { get; set; } = true;

    public string Visibility { get; private set; } = "organization";

    public bool Embeddable { get; private set; } = true;

    // The policy member that allows anonymous reads: share, access or none.
    public string OpenThrough { get; init; } = "none";

    public JsonElement LastBody { get; private set; }

    private string Etag => $"etag-{_generation}";

    public void ChangeElsewhere() => _generation++;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.AbsolutePath;
        if (request.Method == HttpMethod.Get)
        {
            return path switch
            {
                $"/api/v1/console/publications/{PublicationId}/versions/ver-2/document" => StoredDocument(DocumentStatus),
                "/api/v1/published/public-works" => StoredDocument(ReaderStatus),
                _ => Json(Detail())
            };
        }

        LastBody = await request.Content!.ReadFromJsonAsync<JsonElement>(cancellationToken);
        if (LastBody.TryGetProperty("expectedEtag", out var expected) && expected.GetString() != Etag)
        {
            return Json(new { title = "Conflict", detail = "The publication changed since it was read." }, HttpStatusCode.Conflict);
        }

        _generation++;
        if (path.EndsWith("/policy", StringComparison.Ordinal))
        {
            Visibility = LastBody.GetProperty("visibility").GetString()!;
            Embeddable = LastBody.GetProperty("embed").GetProperty("allowEmbedding").GetBoolean();
            return Json(new { route = Route() });
        }

        if (path.EndsWith("/republish", StringComparison.Ordinal))
        {
            Document = LastBody.GetProperty("contentPayload").GetString();
        }

        return Json(Detail());
    }

    private HttpResponseMessage StoredDocument(HttpStatusCode status) =>
        status == HttpStatusCode.OK
            ? Json(new { publicationId = PublicationId, routeSlug = "public-works", kind = "report", revision = 2, versionId = "ver-2", contentPayload = Document })
            : Json(new { title = "Forbidden", detail = "You do not have access." }, status);

    private object Detail() => new { route = Route(), versions = ListsActiveVersion ? new[] { Version(1), Version(2) } : [Version(1)] };

    private object Route() => new
    {
        publicationId = PublicationId,
        routeSlug = "public-works",
        routePath = "/published/public-works",
        kind = "report",
        activeVersionId = "ver-2",
        activeRevision = 2,
        lifecycle = "active",
        etag = Etag,
        policy = new { visibility = Visibility, access = new { allowAnonymous = OpenThrough == "access" }, share = new { allowSharing = OpenThrough == "share", allowAnonymous = OpenThrough == "share" }, embed = new { allowEmbedding = Embeddable, futureLimit = 7 } },
    };

    private static object Version(int revision) => new
    {
        publicationId = PublicationId,
        versionId = $"ver-{revision}",
        revision,
        kind = "report",
        title = "Public works overview",
        sourceMetadataRevision = 41,
        sourceMetadataEtag = "metadata-41",
        createdBy = "ops@honua.test",
        dependencies = new[] { new { kind = "service", refId = "svc-1" } },
        provenance = new[] { new { kind = "job", refId = "import-7" } },
        defaultViewBbox = new { crs = "EPSG:4326", minX = -158.3, minY = 21.2, maxX = -157.6, maxY = 21.7 },
    };

    private static HttpResponseMessage Json(object body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = JsonContent.Create(body) };
}
