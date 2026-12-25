using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Honua.Sdk.Admin.Models;

namespace Honua.Console.Shell.Tests;

public sealed class ServiceImportOperationTests
{
    private static readonly Uri BaseAddress = new("https://server.example/");

    private static readonly ImportStatusCase[] StatusContract = JsonSerializer.Deserialize<ImportStatusCase[]>(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "geoservices-import-status.json")),
        JsonSerializerOptions.Web)!;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StartLayerImport_MapsOnlyTheCurrentTargetsOverwriteAuthorization(bool overwriteExisting)
    {
        string? requestJson = null;
        var operation = CreateOperation(request =>
        {
            requestJson = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { jobId = "job-1", status = 1 }),
            };
        });

        await operation.StartLayerImportAsync(new()
        {
            ServiceUrl = "https://source.example/FeatureServer",
            LayerId = 7,
            TableName = "roads_7",
            OverwriteExisting = overwriteExisting,
        });

        Assert.NotNull(requestJson);
        using var document = JsonDocument.Parse(requestJson);
        Assert.Equal(overwriteExisting, document.RootElement.GetProperty("overwriteExisting").GetBoolean());
    }

    [Fact]
    public async Task StartLayerImport_ForwardsArcGisTokenCredentialsWithTokenUrlAndReferer()
    {
        using var document = await CaptureStartPayloadAsync(new ConsoleServiceImportAuth
        {
            Mode = "arcgis-token",
            Username = "gis-editor",
            Password = "top-secret-password",
            TokenUrl = "https://source.example/portal/sharing/rest/generateToken",
            Referer = "https://console.example",
        });

        var credentials = document.RootElement.GetProperty("credentials");
        Assert.Equal("arcgis-token", credentials.GetProperty("mode").GetString());
        Assert.Equal("gis-editor", credentials.GetProperty("username").GetString());
        Assert.Equal("top-secret-password", credentials.GetProperty("password").GetString());
        Assert.Equal("https://source.example/portal/sharing/rest/generateToken", credentials.GetProperty("tokenUrl").GetString());
        Assert.Equal("https://console.example", credentials.GetProperty("referer").GetString());
    }

    [Fact]
    public async Task StartLayerImport_ForwardsTokenAndBasicCredentialsAndOmitsAnonymous()
    {
        using var tokenDoc = await CaptureStartPayloadAsync(new ConsoleServiceImportAuth { Mode = "token", Token = "tok-123" });
        Assert.Equal("token", tokenDoc.RootElement.GetProperty("credentials").GetProperty("mode").GetString());
        Assert.Equal("tok-123", tokenDoc.RootElement.GetProperty("credentials").GetProperty("accessToken").GetString());

        using var basicDoc = await CaptureStartPayloadAsync(new ConsoleServiceImportAuth { Mode = "basic", Username = "alice", Password = "pw" });
        Assert.Equal("basic", basicDoc.RootElement.GetProperty("credentials").GetProperty("mode").GetString());
        Assert.Equal("alice", basicDoc.RootElement.GetProperty("credentials").GetProperty("username").GetString());
        Assert.Equal("pw", basicDoc.RootElement.GetProperty("credentials").GetProperty("password").GetString());

        using var anonDoc = await CaptureStartPayloadAsync(new ConsoleServiceImportAuth { Mode = "anonymous" });
        Assert.Equal(JsonValueKind.Null, anonDoc.RootElement.GetProperty("credentials").ValueKind);
    }

    private static async Task<JsonDocument> CaptureStartPayloadAsync(ConsoleServiceImportAuth auth)
    {
        string? requestJson = null;
        var operation = CreateOperation(request =>
        {
            requestJson = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            return new HttpResponseMessage(HttpStatusCode.Accepted)
            {
                Content = JsonContent.Create(new { jobId = "job-1", status = 1 }),
            };
        });

        var run = await operation.StartLayerImportAsync(new()
        {
            ServiceUrl = "https://source.example/arcgis/rest/services/Secured/FeatureServer",
            LayerId = 0,
            TableName = "imp_secured_0",
            Auth = auth,
        });

        Assert.True(run.Succeeded);
        Assert.NotNull(requestJson);
        return JsonDocument.Parse(requestJson);
    }

    [Fact]
    public void ImportStatusContract_MatchesEveryPublishedSdkWireValue()
    {
        Assert.Equal(StatusContract.Select(status => (status.Code, status.Name)),
            Enum.GetValues<GeoservicesImportStatus>().Select(status => ((int)status, status.ToString())));
    }

    [Theory]
    [MemberData(nameof(ServerStatuses))]
    public async Task GetImportJob_ServerStatus_MapsLifecycle(string statusJson, string label, string outcome)
    {
        var operation = CreateOperation(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new { jobId = "job-1", status = JsonSerializer.Deserialize<JsonElement>(statusJson) }),
        });

        var job = await operation.GetImportJobAsync("job-1");

        Assert.Equal(label, job.Status);
        Assert.Equal(outcome != "running", job.Terminal);
        Assert.Equal(outcome == "succeeded", job.Succeeded);
        Assert.False(job.TransientFailure);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(-1)]
    [InlineData(99)]
    public async Task GetImportJob_UnrecognizedStatus_KeepsPolling(int? status)
    {
        var operation = CreateOperation(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new { jobId = "job-1", status }),
        });

        var job = await operation.GetImportJobAsync("job-1");

        Assert.Equal("Working", job.Status);
        Assert.False(job.Terminal);
        Assert.False(job.Succeeded);
    }

    [Fact]
    public async Task GetImportJob_UnrecognizedNamedStatus_IsUnsupportedAndTerminal()
    {
        var operation = CreateOperation(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new { jobId = "job-1", status = "Paused" }),
        });

        var job = await operation.GetImportJobAsync("job-1");

        Assert.Equal("Unsupported", job.Status);
        Assert.True(job.Terminal);
        Assert.False(job.Succeeded);
        Assert.False(job.TransientFailure);
    }

    [Fact]
    public async Task Discovery_KeepsTheWarningsOfTheServer()
    {
        var operation = CreateOperation(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new { serviceType = "FeatureServer", serviceName = "Roads", warnings = new[] { "Folder 'Water' could not be read." } }),
        });

        var result = await operation.DiscoverAsync("https://source.example/rest/services");

        Assert.True(result.Succeeded, result.Detail);
        Assert.Equal(["Folder 'Water' could not be read."], result.Warnings);
    }

    [Fact]
    public async Task Discovery_ThatTakesTooLongIsNotCalledUnreachable()
    {
        var operation = CreateOperation(_ => throw new TaskCanceledException("timed out", new TimeoutException()));

        var result = await operation.DiscoverAsync("https://source.example/rest/services");

        Assert.False(result.Succeeded);
        Assert.Contains("did not answer in time, so the Console stopped waiting", result.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("could not be reached", result.Detail, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(HttpStatusCode.RequestTimeout)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.GatewayTimeout)]
    [InlineData(HttpStatusCode.OK)]
    public async Task StartLayerImport_OpenAnswerIsUnconfirmed(HttpStatusCode status)
    {
        var operation = CreateOperation(_ => new HttpResponseMessage(status) { Content = JsonContent.Create(new { }) });

        var run = await operation.StartLayerImportAsync(new() { ServiceUrl = "https://source.example/FeatureServer", LayerId = 7, TableName = "roads_7" });

        Assert.False(run.Succeeded);
        Assert.True(run.Unconfirmed);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Conflict)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task StartLayerImport_RefusalIsConfirmed(HttpStatusCode status)
    {
        var operation = CreateOperation(_ => new HttpResponseMessage(status) { Content = JsonContent.Create(new { }) });

        var run = await operation.StartLayerImportAsync(new() { ServiceUrl = "https://source.example/FeatureServer", LayerId = 7, TableName = "roads_7" });

        Assert.False(run.Succeeded);
        Assert.False(run.Unconfirmed);
    }

    [Fact]
    public async Task GetImportJob_TransientServerError_IsNotTerminal_AndFlagsTransient()
    {
        var operation = CreateOperation(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));

        var job = await operation.GetImportJobAsync("job-1");

        Assert.False(job.Terminal);
        Assert.True(job.TransientFailure);
        Assert.False(job.Succeeded);
    }

    [Fact]
    public async Task GetImportJob_TransportFailure_IsNotTerminal_AndFlagsTransient()
    {
        var operation = CreateOperation(_ => throw new HttpRequestException("connection refused"));

        var job = await operation.GetImportJobAsync("job-1");

        Assert.False(job.Terminal);
        Assert.True(job.TransientFailure);
    }

    [Fact]
    public async Task GetImportJob_Forbidden_IsTerminal_NotTransient()
    {
        var operation = CreateOperation(_ => new HttpResponseMessage(HttpStatusCode.Forbidden));

        var job = await operation.GetImportJobAsync("job-1");

        Assert.True(job.Terminal);
        Assert.False(job.TransientFailure);
        Assert.False(job.Succeeded);
    }

    [Fact]
    public async Task GetImportJob_ServerDeclaredFailure_IsTerminal_NotTransient()
    {
        var operation = CreateOperation(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new { jobId = "job-1", status = (int)GeoservicesImportStatus.Failed, errorMessage = "import failed" }),
        });

        var job = await operation.GetImportJobAsync("job-1");

        Assert.True(job.Terminal);
        Assert.False(job.TransientFailure);
        Assert.False(job.Succeeded);
    }

    [Fact]
    public async Task GetImportJob_CompletedWithAnUnverifiedVerdict_IsNotASuccess()
    {
        var operation = CreateOperation(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new
            {
                jobId = "job-1",
                status = "Completed",
                fidelityVerdict = "unverified",
                failedAttachments = 2,
                attachmentsProcessed = 8,
                warnings = new[] { "Layer left unstyled." },
                fidelityDifferences = new[] { new { code = "fidelity.renderer.partial", severity = "warning", summary = "Unsupported renderer parts were dropped." } },
            }),
        });

        var job = await operation.GetImportJobAsync("job-1");

        Assert.Equal("Completed, unverified", job.Status);
        Assert.True(job.Terminal);
        Assert.False(job.Succeeded);
        Assert.True(job.Unverified);
        Assert.Equal(
            ["Fidelity: unverified.", "2 of 10 attachment(s) were not copied.", "Unsupported renderer parts were dropped.", "Layer left unstyled."],
            job.Differences);
    }

    [Fact]
    public async Task GetImportJob_CompletedAtFullFidelity_StaysASuccess()
    {
        var operation = CreateOperation(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new { jobId = "job-1", status = "Completed", fidelityVerdict = "full-fidelity" }),
        });

        var job = await operation.GetImportJobAsync("job-1");

        Assert.Equal("Completed", job.Status);
        Assert.True(job.Succeeded);
        Assert.Empty(job.Differences);
    }

    public static IEnumerable<object[]> ServerStatuses()
    {
        foreach (var status in StatusContract)
        {
            yield return [JsonSerializer.Serialize(status.Code), status.Label, status.Outcome];
            yield return [JsonSerializer.Serialize(status.Name), status.Label, status.Outcome];
        }
    }

    private sealed record ImportStatusCase(int Code, string Name, string Label, string Outcome);

    private static HonuaServerConsoleServiceImportOperation CreateOperation(
        Func<HttpRequestMessage, HttpResponseMessage> responder)
    {
        var httpClient = new HttpClient(new StubHandler(responder)) { BaseAddress = BaseAddress };
        var client = new HonuaAdminOperateHttpClient(
            httpClient,
            new HonuaAdminOperateClientOptions(BaseAddress, "test-key"));
        return new HonuaServerConsoleServiceImportOperation(client);
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}
