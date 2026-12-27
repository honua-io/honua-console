using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Security;
using Honua.Console.Shell.Services;
using Honua.Console.TestFixtures;

namespace Honua.Console.Shell.Tests;

// A cleared-condition 404 is a stale-finding refresh, the body is bare JSON, and mutations go through the approval gateway.
public sealed partial class ConsoleOpsFindingsClientTests
{
    private const string UnreadOperations =
        "The server did not report that it read all its workflow operations, so findings about them can be missing.";

    [Fact]
    public async Task ListDeserializesFindingsAndAttachesAdminKey()
    {
        var handler = new RecordingHandler(request =>
            request.Method == HttpMethod.Get
                ? JsonResponse(BuildList(), OpsFindingsJsonContext.Default.OpsFindingsListResponse)
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        var client = CreateClient(handler, adminApiKey: "admin-key");

        var result = await client.ListAsync();

        Assert.Equal(OperateSectionStatus.Allowed, result.Status);
        Assert.Equal(2, result.Value!.Findings!.Count);

        var request = Assert.Single(handler.Requests);
        Assert.True(request.Headers.TryGetValues("X-API-Key", out var values) && values.Single() == "admin-key");
        Assert.EndsWith("/api/v1/admin/observability/findings", request.RequestUri!.AbsolutePath, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"findings":[],"evidencePosture":{"status":"complete","sources":[{"sourceId":"honua_ops_findings.workflow_operations","completeness":"complete"}]}}""", "")]
    [InlineData("""{"findings":[],"evidencePosture":{"status":"partial","sources":[{"sourceId":"honua_ops_findings.gp_queue","completeness":"complete"},{"sourceId":"honua_ops_findings.workflow_operations","completeness":"unavailable","reasonCodes":["sourceUnavailable"]}]}}""", UnreadOperations)]
    [InlineData("""{"findings":[]}""", UnreadOperations)]
    public async Task ListIsPartialUnlessTheWorkflowOperationsWereRead(string body, string message)
    {
        var client = CreateClient(new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        }));

        var result = await client.ListAsync();

        Assert.Equal((message.Length > 0, message), (result.PartialResult, result.Message));
    }

    [Fact]
    public async Task ListFlagsOtherIncompleteEvidenceSources()
    {
        const string body = """{"findings":[],"evidencePosture":{"status":"partial","sources":[{"sourceId":"honua_ops_findings.workflow_operations","completeness":"complete"},{"sourceId":"honua_ops_findings.gp_queue","completeness":"unavailable"}]}}""";
        var client = CreateClient(new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        }));

        var result = await client.ListAsync();

        Assert.True(result.PartialResult);
        Assert.Contains("honua_ops_findings.gp_queue", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnswerThatBreaksOff_IsAFailedRead()
    {
        var client = CreateClient(new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(new BrokenStream()),
        }));

        var result = await client.ListAsync();

        Assert.Equal(
            (OperateSectionStatus.Unavailable, "The honua-server ops-findings API is unreachable or returned an unreadable response."),
            (result.Status, result.Message));
    }

    [Fact]
    public async Task AnswerToAProposalThatBreaksOff_LeavesOpenWhetherItWasCreated()
    {
        var client = CreateClient(new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(new BrokenStream()),
        }), sessions: BearerSessions());

        var result = await client.ProposeAsync("finding-1");

        Assert.Equal(
            (OperateSectionStatus.Unavailable, "The server gave no usable answer, so it is not known whether the request was carried out."),
            (result.Status, result.Message));
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.GatewayTimeout)]
    public async Task ProposeThatTheGatewayFails_LeavesOpenWhetherItWasCarriedOut(HttpStatusCode code)
    {
        var client = CreateClient(new RecordingHandler(_ => new HttpResponseMessage(code)), sessions: BearerSessions());

        var result = await client.ProposeAsync("finding-1");

        Assert.Equal(
            (OperateSectionStatus.Unavailable, "The server gave no usable answer, so it is not known whether the request was carried out."),
            (result.Status, result.Message));
    }

    [Fact]
    public async Task ProposeReturnsProposalCreatedWithProposalId()
    {
        var handler = new RecordingHandler(request =>
            request.Method == HttpMethod.Post
                ? JsonResponse(
                    new OpsFindingProposeResponse
                    {
                        FindingId = "platform-release-skew-abc123",
                        Status = "ProposalCreated",
                        ProposalId = "prop-42"
                    },
                    OpsFindingsJsonContext.Default.OpsFindingProposeResponse)
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        var client = CreateClient(handler, sessions: BearerSessions());

        var result = await client.ProposeAsync("platform-release-skew-abc123");

        Assert.Equal(OperateSectionStatus.Allowed, result.Status);
        Assert.Equal("ProposalCreated", result.Value!.Status);
        Assert.Equal("prop-42", result.Value.ProposalId);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.EndsWith(
            "/api/v1/admin/observability/findings/platform-release-skew-abc123/propose",
            request.RequestUri!.AbsolutePath,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task ProposePrefersSignedInOperatorBearerOverConfiguredAdminKey()
    {
        var handler = new RecordingHandler(_ => JsonResponse(
            new OpsFindingProposeResponse
            {
                FindingId = "finding-1",
                Status = "ProposalCreated",
                ProposalId = "prop-42"
            },
            OpsFindingsJsonContext.Default.OpsFindingProposeResponse));
        var sessions = new InMemoryConsoleAccountSessionStore();
        await sessions.SaveSessionAsync(new ConsoleAccountSession
        {
            ProfileId = "live",
            AccessToken = "operator-alice-bearer"
        });
        var client = CreateClient(handler, adminApiKey: "shared-admin-key", sessions: sessions);

        _ = await client.ProposeAsync("finding-1");

        var request = Assert.Single(handler.Requests);
        Assert.Equal(new AuthenticationHeaderValue("Bearer", "operator-alice-bearer"), request.Headers.Authorization);
        Assert.False(request.Headers.Contains("X-API-Key"));
    }

    [Fact]
    public async Task ProposeInteractiveSentinelFailsClosedWithoutSharedAdminIdentity()
    {
        var handler = new RecordingHandler(_ => throw new InvalidOperationException("Request must not be sent."));
        var sessions = new InMemoryConsoleAccountSessionStore();
        await sessions.SaveSessionAsync(new ConsoleAccountSession
        {
            ProfileId = "live",
            AccessToken = ConsoleAuthConstants.SessionSentinelPrefix + "live"
        });
        var client = CreateClient(handler, adminApiKey: "shared-admin-key", sessions: sessions);

        var result = await client.ProposeAsync("finding-1");

        Assert.Equal(OperateSectionStatus.Forbidden, result.Status);
        Assert.Contains("sign in", result.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task ProposeClearedConditionMapsToMissingForRefresh()
    {
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        var client = CreateClient(handler, sessions: BearerSessions());

        var result = await client.ProposeAsync("gone-finding");

        Assert.Equal(OperateSectionStatus.Missing, result.Status);
        Assert.Null(result.Value);
        Assert.Contains("cleared", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AcknowledgePostsToTheFindingAcknowledgeRouteWithTheOperatorBearer()
    {
        var handler = new RecordingHandler(_ => JsonResponse(
            new OpsFindingAcknowledgeResponse
            {
                FindingId = "slo-burn/tiles",
                AcknowledgedAt = DateTimeOffset.Parse("2026-12-05T10:00:00Z", System.Globalization.CultureInfo.InvariantCulture),
                AcknowledgedBy = "admin"
            },
            OpsFindingsJsonContext.Default.OpsFindingAcknowledgeResponse));
        var client = CreateClient(handler, sessions: BearerSessions());

        var result = await client.AcknowledgeAsync("slo-burn/tiles");

        Assert.Equal(OperateSectionStatus.Allowed, result.Status);
        Assert.Equal("admin", result.Value!.AcknowledgedBy);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.EndsWith(
            "/api/v1/admin/observability/findings/slo-burn%2Ftiles/acknowledge",
            request.RequestUri!.AbsoluteUri,
            StringComparison.Ordinal);
        Assert.NotNull(request.Headers.Authorization);
    }

    [Fact]
    public async Task AcknowledgeOfAFindingNoLongerOpenMapsToMissingForRefresh()
    {
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        var client = CreateClient(handler, sessions: BearerSessions());

        var result = await client.AcknowledgeAsync("cleared-finding");

        Assert.Equal(OperateSectionStatus.Missing, result.Status);
        Assert.Contains("no longer open", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AcknowledgeShowsTheServerReasonWhenAcknowledgementIsUnavailable()
    {
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
        {
            Content = new StringContent(
                """{"title":"Service Unavailable","detail":"Acknowledgements need the PostgreSQL control-plane store, which this server is not using."}""",
                System.Text.Encoding.UTF8,
                "application/problem+json")
        });
        var client = CreateClient(handler, sessions: BearerSessions());

        var result = await client.AcknowledgeAsync("slo-burn");

        Assert.Equal(OperateSectionStatus.Unavailable, result.Status);
        Assert.Contains("PostgreSQL control-plane store", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ListNoProfileReturnsMissingBindingWithoutCallingServer()
    {
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        var profiles = new InMemoryConsoleEnvironmentProfileStore([], activeProfileId: null);
        var client = new HttpConsoleOpsFindingsClient(
            new HttpClient(handler),
            profiles,
            new InMemoryConsoleAccountSessionStore(),
            adminApiKey: "admin-key");

        var result = await client.ListAsync();

        Assert.Equal(OperateSectionStatus.Unavailable, result.Status);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public void MapperProjectsSeverityChipSubjectRowsAndAction()
    {
        var findings = OpsFindingsMapper.Map(BuildList());

        var skew = findings.Single(f => f.Rule == "platform-release-skew");
        Assert.Equal("warning", skew.Severity.NormalizedState);
        Assert.True(skew.HasAction);
        Assert.Equal("Deploy", skew.RecommendedAction!.Kind);
        Assert.Contains(skew.Subject, row => row.Label == "Release" && row.Value == "2026.06.1");
        Assert.Single(skew.EvidenceRefs);

        var info = findings.Single(f => f.Rule == "gp-queue-idle");
        Assert.Equal("info", info.Severity.NormalizedState);
        Assert.False(info.HasAction);
        // Only populated subject identifiers are surfaced.
        Assert.DoesNotContain(info.Subject, row => row.Label == "Channel");
    }

    [Fact]
    public void MapperShowsAShortResourceNameAndKeepsTheFullIdentifierForDetails()
    {
        const string target = "arn:aws:cloudwatch:us-east-1:000000000000:alarm:honua-database-storage";
        var finding = Assert.Single(OpsFindingsMapper.Map(new OpsFindingsListResponse
        {
            Findings =
            [
                new OpsFindingResponse
                {
                    Id = "alarm", Rule = "watchdog-incident", Severity = "Info",
                    Title = "Watchdog incident: diagnosed:database_storage_low",
                    Subject = new OpsFindingSubjectResponse { TargetId = target }
                }
            ]
        }));

        var row = Assert.Single(finding.Subject);
        Assert.Equal("honua-database-storage", row.Value);
        Assert.Equal(target, row.FullValue);
        Assert.Equal("Watchdog incident: database storage low", finding.Title);
        Assert.Equal("Watchdog incident", finding.RuleLabel);
        Assert.False(finding.IsOpen);
    }

    [Fact]
    public void MapperFormatsDetectedAndAcknowledgedTimestampsInViewerLocalTimeZone()
    {
        var hawaii = TimeZoneInfo.CreateCustomTimeZone("Pacific/Honolulu", TimeSpan.FromHours(-10), "Hawaii Standard Time", "HST");
        var detectedUtc = DateTimeOffset.Parse("2026-06-06T09:59:00Z");
        var acknowledgedUtc = DateTimeOffset.Parse("2026-06-06T10:15:30Z");
        var mapped = OpsFindingsMapper.Map(
            new OpsFindingsListResponse
            {
                Findings =
                [
                    new OpsFindingResponse
                    {
                        Id = "auth-lockout-1",
                        Rule = "repeated-sign-in-failures",
                        Severity = "Warning",
                        Title = "Repeated sign-in failures",
                        DetectedAt = detectedUtc,
                        AcknowledgedAt = acknowledgedUtc,
                        AcknowledgedBy = "operator@example.com"
                    },
                    new OpsFindingResponse
                    {
                        Id = "unknown-time",
                        Rule = "object-storage-unhealthy",
                        Severity = "Warning",
                        Title = "Object storage unavailable"
                    }
                ]
            },
            hawaii);

        Assert.Equal("2026-06-05 23:59:00 HST", mapped[0].DetectedAt);
        Assert.Equal(detectedUtc, mapped[0].DetectedAtValue);
        Assert.Equal("2026-06-06 00:15:30 HST", mapped[0].Acknowledgement!.AcknowledgedAt);
        Assert.Equal(acknowledgedUtc, mapped[0].Acknowledgement!.AcknowledgedAtValue);
        Assert.Equal("unknown", mapped[1].DetectedAt);
        Assert.Equal(default, mapped[1].DetectedAtValue);
    }

    private static HttpConsoleOpsFindingsClient CreateClient(
        HttpMessageHandler handler,
        string? adminApiKey = null,
        IConsoleAccountSessionStore? sessions = null)
    {
        var profile = new ConsoleEnvironmentProfile
        {
            Id = "live",
            DisplayName = "Live Server Alpha",
            ServerBaseUri = new Uri("https://server.example"),
            UpdatedAt = DateTimeOffset.Parse("2026-06-06T10:00:00Z"),
            Account = new ConsoleAccountBinding
            {
                AuthMode = ConsoleAccountAuthMode.AccountRbac,
                AccountId = "operator.live"
            }
        };
        var profiles = new InMemoryConsoleEnvironmentProfileStore([profile], activeProfileId: profile.Id);
        return new HttpConsoleOpsFindingsClient(
            new HttpClient(handler),
            profiles,
            sessions ?? new InMemoryConsoleAccountSessionStore(),
            adminApiKey);
    }

    private static OpsFindingsListResponse BuildList() => new()
    {
        GeneratedAt = DateTimeOffset.Parse("2026-06-06T10:00:00Z"),
        Findings =
        [
            new OpsFindingResponse
            {
                Id = "platform-release-skew-abc123",
                Rule = "platform-release-skew",
                Severity = "Warning",
                Title = "Platform planes are skewed from the declared release",
                Explanation = "The worker plane is not co-versioned with release 2026.06.1.",
                DetectedAt = DateTimeOffset.Parse("2026-06-06T09:59:00Z"),
                Subject = new OpsFindingSubjectResponse { ReleaseVersion = "2026.06.1" },
                EvidenceRefs = ["release:2026.06.1"],
                RecommendedAction = new OpsFindingActionResponse
                {
                    Kind = "Deploy",
                    Summary = "Roll the worker plane to the declared release.",
                    Reason = "Restore co-versioning before the next coordinated deploy."
                }
            },
            new OpsFindingResponse
            {
                Id = "gp-queue-idle-def456",
                Rule = "gp-queue-idle",
                Severity = "Info",
                Title = "Geoprocessing queue is idle",
                Explanation = "No active geoprocessing jobs in the current window.",
                DetectedAt = DateTimeOffset.Parse("2026-06-06T09:58:00Z"),
                Subject = new OpsFindingSubjectResponse { WorkloadId = "local" },
                EvidenceRefs = []
            }
        ]
    };

    private static IConsoleAccountSessionStore BearerSessions()
    {
        var sessions = new InMemoryConsoleAccountSessionStore();
        sessions.SaveSessionAsync(new ConsoleAccountSession
        {
            ProfileId = "live",
            AccessToken = "operator-test-bearer"
        }).GetAwaiter().GetResult();
        return sessions;
    }

    private static HttpResponseMessage JsonResponse<T>(T value, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> typeInfo)
    {
        var json = JsonSerializer.Serialize(value, typeInfo);
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
    }

    private sealed class RecordingHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(CloneRequest(request));
            return Task.FromResult(responder(request));
        }

        private static HttpRequestMessage CloneRequest(HttpRequestMessage request)
        {
            var clone = new HttpRequestMessage(request.Method, request.RequestUri);
            foreach (var header in request.Headers)
            {
                clone.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }

            return clone;
        }
    }
}
