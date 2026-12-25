using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Honua.Console.Contracts;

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

    public List<string> Changes { get; } = [];

    public int LiveRevision { get; private set; } = 2;

    public bool ReadsFail { get; set; }

    public bool ReadsFailAfterAChange { get; init; }

    // Answers a change in place of the server, for a refusal or a lost answer.
    public Func<HttpResponseMessage>? ChangeAnswer { get; set; }

    public bool ChangesAreNotSent { get; init; }

    public bool StoresTheChangeFirst { get; init; }

    public bool ChangesElsewhereBeforeAChange { get; init; }

    // The titles of the reports that a list shows, each at the address of its position.
    public List<string> Listed { get; } = [];

    public Task ChangeGate { get; init; } = Task.CompletedTask;

    private string Etag => $"etag-{_generation}";

    public void ChangeElsewhere() => _generation++;

    public void StoreAnEarlierChange()
    {
        LiveRevision++;
        ChangeElsewhere();
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.AbsolutePath;
        if (request.Method == HttpMethod.Get)
        {
            return Read(request.RequestUri);
        }

        if (ChangesAreNotSent)
        {
            request.Options.Set(ConsoleWriteOutcome.NotSent, true);
            throw new HttpRequestException("The Console session changed.");
        }

        Changes.Add(path);
        LastBody = await request.Content!.ReadFromJsonAsync<JsonElement>(cancellationToken);
        return await ChangeAsync(path);
    }

    private async Task<HttpResponseMessage> ChangeAsync(string path)
    {
        await ChangeGate;
        ReadsFail |= ReadsFailAfterAChange;
        if (ChangeAnswer is { } answer)
        {
            StoreUnconfirmed();
            return answer();
        }

        if (ChangesElsewhereBeforeAChange)
        {
            ChangeElsewhere();
        }

        if (LastBody.TryGetProperty("expectedEtag", out var expected) && expected.GetString() != Etag)
        {
            return Json(new { title = "Conflict", detail = "Route was modified concurrently (etag mismatch)." }, HttpStatusCode.Conflict);
        }

        _generation++;
        if (path.EndsWith("/policy", StringComparison.Ordinal))
        {
            Visibility = LastBody.GetProperty("visibility").GetString()!;
            Embeddable = LastBody.GetProperty("embed").GetProperty("allowEmbedding").GetBoolean();
            return Json(new { route = Route() });
        }

        // Without a content the live one stays.
        if (path.EndsWith("/republish", StringComparison.Ordinal) && LastBody.TryGetProperty("contentPayload", out var content))
        {
            Document = content.GetString();
        }

        return Json(Detail());
    }

    private HttpResponseMessage Read(Uri address)
    {
        var path = address.AbsolutePath;
        if (ReadsFail)
        {
            return Json(new { title = "Service Unavailable" }, HttpStatusCode.ServiceUnavailable);
        }

        var live = $"/versions/ver-{LiveRevision}";
        return path switch
        {
            "/api/v1/published/public-works" => StoredDocument(ReaderStatus),
            "/api/v1/console/publications" => List(address),
            _ when path.EndsWith($"{live}/document", StringComparison.Ordinal) => StoredDocument(DocumentStatus),
            _ when path.EndsWith(live, StringComparison.Ordinal) => Json(Version(LiveRevision)),
            _ => Json(Detail(path.Split('/')[5]))
        };
    }

    // One publication on each page, so that a reader has to follow the cursor.
    private HttpResponseMessage List(Uri address)
    {
        var index = int.Parse(address.Query.Split("cursor=").ElementAtOrDefault(1) ?? "0", System.Globalization.CultureInfo.InvariantCulture);
        var items = Listed.Skip(index).Take(1).Select(title => new
        {
            route = new { publicationId = $"pub-listed-{index}", routeSlug = $"listed-{index}", kind = "report", activeVersionId = "ver-1", activeRevision = 1, lifecycle = "active", etag = "etag", policy = new { visibility = "private" } },
            versions = new[] { new { versionId = "ver-1", revision = 1, kind = "report", title } }
        }).ToArray();
        return Json(new { items, total = Listed.Count, nextCursor = index + 1 < Listed.Count ? $"{index + 1}" : null });
    }

    private void StoreUnconfirmed()
    {
        if (StoresTheChangeFirst)
        {
            StoreAnEarlierChange();
        }
    }

    private HttpResponseMessage StoredDocument(HttpStatusCode status) =>
        status == HttpStatusCode.OK
            ? Json(new { publicationId = PublicationId, routeSlug = "public-works", kind = "report", revision = LiveRevision, versionId = $"ver-{LiveRevision}", contentPayload = Document })
            : Json(new { title = "Forbidden", detail = "You do not have access." }, status);

    private object Detail(string publicationId = PublicationId) => new
    {
        route = Route(publicationId),
        versions = Enumerable.Range(1, ListsActiveVersion ? LiveRevision : LiveRevision - 1).Select(Version).ToArray()
    };

    private object Route(string publicationId = PublicationId) => new
    {
        publicationId,
        routeSlug = "public-works",
        routePath = "/published/public-works",
        kind = "report",
        activeVersionId = $"ver-{LiveRevision}",
        activeRevision = LiveRevision,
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

    public static HttpResponseMessage Json(object body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = JsonContent.Create(body) };
}
