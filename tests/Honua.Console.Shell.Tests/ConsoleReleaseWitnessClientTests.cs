using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.Shell.Tests;

public sealed class ConsoleReleaseWitnessClientTests
{
    [Fact]
    public async Task ObserveBindsExactRuntimePublicationAndStructuredAuditOperation()
    {
        var handler = new RecordingHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/api/v1/admin/version" => Json("{\"data\":{\"sourceRevision\":\"" + new string('a', 40) + "\"}}"),
            "/api/v1/console/publications" => Json("""
                {"items":[{"route":{"publicationId":"pub-1","kind":"map","activeVersionId":"active-1","routePath":"/share/map-1"},
                 "versions":[{"versionId":"active-1","sourceContentId":"item-1","contentVersionId":"version-1","contentHash":"sha256-content"}]}]}
                """),
            "/api/v1/console/publications/pub-1" => Json("""
                {"route":{"publicationId":"pub-1","kind":"map","activeVersionId":"active-1","routePath":"/share/map-1"},
                 "versions":[{"versionId":"active-1","sourceContentId":"item-1","contentVersionId":"version-1","contentHash":"sha256-content"}]}
                """),
            "/api/v1/admin/observability/audit" => Json("""
                {"items":[{"auditId":7,"resourceType":"operation_proposal","resourceId":"proposal-1",
                 "action":"operation.applied","outcome":"Success","correlationId":"corr-1",
                 "details":"{\"executionOperationId\":\"operation-1\"}"}]}
                """),
            "/api/v1/admin/observability/audit/verify" => Json("""{"verified":true}"""),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        });
        var client = CreateClient(handler);

        var result = await client.ObserveAsync(new("map", "item-1", "version-1", "sha256-content", "proposal-1"));

        Assert.True(result.IsAllowed, result.Message + " " + result.Detail);
        Assert.Equal(new string('a', 40), result.Value!.ServerSourceRevision);
        Assert.Equal("pub-1", result.Value.PublicationId);
        Assert.Equal("https://server.example/share/map-1", result.Value.PublicUrl);
        Assert.Equal("corr-1", result.Value.AuditCorrelationId);
        Assert.Equal("operation-1", result.Value.AuditExecutionOperationId);
        Assert.All(handler.Requests, request =>
            Assert.Equal("operator-test-bearer", request.Headers.Authorization?.Parameter));
    }

    [Fact]
    public async Task ObserveRefusesAuditWithoutIndependentStructuredOperationIdentity()
    {
        var handler = new RecordingHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/api/v1/admin/version" => Json("{\"data\":{\"sourceRevision\":\"" + new string('a', 40) + "\"}}"),
            "/api/v1/console/publications" => Json("""
                {"items":[{"route":{"publicationId":"pub-1","kind":"map","activeVersionId":"active-1","routePath":"/share/map-1"},
                 "versions":[{"versionId":"active-1","sourceContentId":"item-1","contentVersionId":"version-1","contentHash":"sha256-content"}]}]}
                """),
            "/api/v1/console/publications/pub-1" => Json("""
                {"route":{"publicationId":"pub-1","kind":"map","activeVersionId":"active-1","routePath":"/share/map-1"},
                 "versions":[{"versionId":"active-1","sourceContentId":"item-1","contentVersionId":"version-1","contentHash":"sha256-content"}]}
                """),
            "/api/v1/admin/observability/audit" => Json("""
                {"items":[{"resourceId":"proposal-1","action":"operation.applied","outcome":"Success",
                 "correlationId":"corr-1","details":"{}"}]}
                """),
            _ => throw new InvalidOperationException(request.RequestUri.AbsolutePath),
        });
        var client = CreateClient(handler);

        var result = await client.ObserveAsync(new("map", "item-1", "version-1", "sha256-content", "proposal-1"));

        Assert.False(result.IsAllowed);
        Assert.Contains("omits executionOperationId", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ObservePagesPublicationsUntilTheBoundItemIsFound()
    {
        var handler = new RecordingHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/api/v1/admin/version" => Json("{\"data\":{\"sourceRevision\":\"" + new string('a', 40) + "\"}}"),
            "/api/v1/console/publications" when !request.RequestUri.Query.Contains("cursor=", StringComparison.Ordinal) => Json("""
                {"items":[{"route":{"publicationId":"pub-other","kind":"map","activeVersionId":"other-1","routePath":"/share/other"},
                 "versions":[{"versionId":"other-1","sourceContentId":"item-other","contentVersionId":"v-other","contentHash":"h"}]}],"nextCursor":"page-2"}
                """),
            "/api/v1/console/publications" when request.RequestUri.Query.Contains("cursor=page-2", StringComparison.Ordinal) => Json("""
                {"items":[{"route":{"publicationId":"pub-1","kind":"map","activeVersionId":"active-1","routePath":"/share/map-1"},
                 "versions":[{"versionId":"active-1","sourceContentId":"item-1","contentVersionId":"version-1","contentHash":"sha256-content"}]}]}
                """),
            "/api/v1/console/publications/pub-1" => Json("""
                {"route":{"publicationId":"pub-1","kind":"map","activeVersionId":"active-1","routePath":"/share/map-1"},
                 "versions":[{"versionId":"active-1","sourceContentId":"item-1","contentVersionId":"version-1","contentHash":"sha256-content"}]}
                """),
            "/api/v1/admin/observability/audit" => Json("""
                {"items":[{"auditId":7,"resourceType":"operation_proposal","resourceId":"proposal-1",
                 "action":"operation.applied","outcome":"Success","correlationId":"corr-1",
                 "details":"{\"executionOperationId\":\"operation-1\"}"}]}
                """),
            "/api/v1/admin/observability/audit/verify" => Json("""{"verified":true}"""),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        });
        var client = CreateClient(handler);

        var result = await client.ObserveAsync(new("map", "item-1", "version-1", "sha256-content", "proposal-1"));

        Assert.True(result.IsAllowed, result.Message + " " + result.Detail);
        Assert.Equal(2, handler.Requests.Count(request => request.RequestUri!.AbsolutePath == "/api/v1/console/publications"));
    }

    [Theory]
    [InlineData("app")]
    [InlineData("generated-app")]
    public async Task ObserveMatchesCanonicalAndLegacyAppPublicationKind(string publicationKind)
    {
        var handler = new RecordingHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/api/v1/admin/version" => Json("{\"data\":{\"sourceRevision\":\"" + new string('a', 40) + "\"}}"),
            "/api/v1/console/publications" => Json($$"""
                {"items":[{"route":{"publicationId":"pub-app","kind":"{{publicationKind}}","activeVersionId":"active-app","routePath":"/share/app-1"},
                 "versions":[{"versionId":"active-app","sourceContentId":"item-app","contentVersionId":"version-app","contentHash":"sha256-app"}]}]}
                """),
            "/api/v1/console/publications/pub-app" => Json($$"""
                {"route":{"publicationId":"pub-app","kind":"{{publicationKind}}","activeVersionId":"active-app","routePath":"/share/app-1"},
                 "versions":[{"versionId":"active-app","sourceContentId":"item-app","contentVersionId":"version-app","contentHash":"sha256-app"}]}
                """),
            "/api/v1/admin/observability/audit" => Json("""
                {"items":[{"auditId":9,"resourceType":"operation_proposal","resourceId":"proposal-app",
                 "action":"operation.applied","outcome":"Success","correlationId":"corr-app",
                 "details":"{\"executionOperationId\":\"operation-app\"}"}]}
                """),
            "/api/v1/admin/observability/audit/verify" => Json("""{"verified":true}"""),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        });
        var client = CreateClient(handler);

        var result = await client.ObserveAsync(new("app", "item-app", "version-app", "sha256-app", "proposal-app"));

        Assert.True(result.IsAllowed, result.Message + " " + result.Detail);
        Assert.Equal("pub-app", result.Value!.PublicationId);
    }

    [Theory]
    [InlineData("transport")]
    [InlineData("body")]
    public async Task ObserveFailureOffersReloadWithoutClientInternalDetail(string failure)
    {
        var handler = new RecordingHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/api/v1/admin/version" => Json("{\"data\":{\"sourceRevision\":\"" + new string('a', 40) + "\"}}"),
            "/api/v1/console/publications" when failure == "transport" => throw new HttpRequestException("TypeError: Failed to fetch"),
            "/api/v1/console/publications" => Json("{\"items\":[{\"route\":"),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        });
        var client = CreateClient(handler);

        var result = await client.ObserveAsync(new("map", "item-1", "version-1", "sha256-content", "proposal-1"));

        Assert.False(result.IsAllowed);
        Assert.Equal("The candidate release evidence could not be read. Reload to try again.", result.Message);
        Assert.Null(result.Detail);
    }

    [Theory]
    [InlineData("javascript:void(0)")]
    [InlineData("https://other.example/share/map-1")]
    [InlineData("http://server.example/share/map-1")]
    public async Task ObserveRefusesAPublicRouteOffThisServer(string routePath)
    {
        var client = CreateClient(new RecordingHandler(request => WitnessReply(request, routePath)));

        var result = await client.ObserveAsync(new("map", "item-1", "version-1", "sha256-content", "proposal-1"));

        Assert.False(result.IsAllowed);
        Assert.Null(result.Value);
        Assert.Equal("The active publication's public route is not on this server.", result.Message);
    }

    [Fact]
    public async Task ObserveAcceptsAnExplicitDefaultPortOnThisServer()
    {
        var client = CreateClient(new RecordingHandler(request => WitnessReply(request, "https://server.example:443/share/map-1")));

        var result = await client.ObserveAsync(new("map", "item-1", "version-1", "sha256-content", "proposal-1"));

        Assert.True(result.IsAllowed, result.Message);
        Assert.Equal("https://server.example/share/map-1", result.Value!.PublicUrl);
    }

    [Fact]
    public async Task ObserveRefusesPublicationsPageMissingRequiredItems()
    {
        var handler = new RecordingHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/api/v1/admin/version" => Json("{\"data\":{\"sourceRevision\":\"" + new string('a', 40) + "\"}}"),
            "/api/v1/console/publications" => Json("{}"),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        });
        var client = CreateClient(handler);

        var result = await client.ObserveAsync(new("map", "item-1", "version-1", "sha256-content", "proposal-1"));

        Assert.False(result.IsAllowed);
        Assert.Equal("The candidate release evidence could not be read. Reload to try again.", result.Message);
    }

    private static HttpResponseMessage WitnessReply(HttpRequestMessage request, string routePath) => request.RequestUri!.AbsolutePath switch
    {
        "/api/v1/admin/version" => Json("{\"data\":{\"sourceRevision\":\"" + new string('a', 40) + "\"}}"),
        "/api/v1/console/publications" => Json("""
            {"items":[{"route":{"publicationId":"pub-1","kind":"map","activeVersionId":"active-1","routePath":"/share/map-1"},
             "versions":[{"versionId":"active-1","sourceContentId":"item-1","contentVersionId":"version-1","contentHash":"sha256-content"}]}]}
            """),
        "/api/v1/console/publications/pub-1" => Json(
            "{\"route\":{\"publicationId\":\"pub-1\",\"kind\":\"map\",\"activeVersionId\":\"active-1\",\"routePath\":"
            + System.Text.Json.JsonSerializer.Serialize(routePath)
            + "},\"versions\":[{\"versionId\":\"active-1\",\"sourceContentId\":\"item-1\",\"contentVersionId\":\"version-1\",\"contentHash\":\"sha256-content\"}]}"),
        "/api/v1/admin/observability/audit" => Json("""
            {"items":[{"auditId":7,"resourceType":"operation_proposal","resourceId":"proposal-1",
             "action":"operation.applied","outcome":"Success","correlationId":"corr-1",
             "details":"{\"executionOperationId\":\"operation-1\"}"}]}
            """),
        "/api/v1/admin/observability/audit/verify" => Json("""{"verified":true}"""),
        _ => new HttpResponseMessage(HttpStatusCode.NotFound),
    };

    private static HttpConsoleReleaseWitnessClient CreateClient(HttpMessageHandler handler)
    {
        var profile = new ConsoleEnvironmentProfile
        {
            Id = "live",
            DisplayName = "Candidate",
            ServerBaseUri = new Uri("https://server.example"),
            UpdatedAt = DateTimeOffset.Parse("2026-08-21T00:00:00Z"),
            Account = new ConsoleAccountBinding { AuthMode = ConsoleAccountAuthMode.AccountRbac, AccountId = "operator.live" },
        };
        var profiles = new InMemoryConsoleEnvironmentProfileStore([profile], activeProfileId: profile.Id);
        var sessions = new InMemoryConsoleAccountSessionStore();
        sessions.SaveSessionAsync(new ConsoleAccountSession { ProfileId = profile.Id, AccessToken = "operator-test-bearer" })
            .GetAwaiter().GetResult();
        return new HttpConsoleReleaseWitnessClient(new HttpClient(handler), profiles, sessions);
    }

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json"),
    };

    private sealed class RecordingHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var clone = new HttpRequestMessage(request.Method, request.RequestUri)
            {
                Headers = { Authorization = request.Headers.Authorization is { } auth
                    ? new AuthenticationHeaderValue(auth.Scheme, auth.Parameter)
                    : null },
            };
            Requests.Add(clone);
            return Task.FromResult(responder(request));
        }
    }
}
