using System.Net;
using System.Text;
using Honua.Console.Contracts;
using Honua.Console.Shell.DependencyInjection;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed partial class AdminLongRunningWriteTests
{
    private static readonly Uri BaseAddress = new("https://honua.test");

    [Fact]
    public async Task QueuedPublish_IsNotReportedAsALiveLayer()
    {
        var operation = new HonuaServerServiceLayerPublishOperation(CreateClient(_ => Json(HttpStatusCode.Accepted, """
            {"success":true,"data":{"jobId":"job-7","statusUrl":"/api/v1/admin/connections/c1/layers/jobs/job-7","rowsTotal":250000,"status":"Queued"}}
            """)));

        var result = await operation.PublishAsync(new ServiceLayerPublishCommand
        {
            ConnectionId = "c1",
            Schema = "public",
            Table = "parcels",
            LayerName = "Parcels",
            ServiceName = "county"
        });

        Assert.False(result.Succeeded, result.Detail);
        Assert.NotEqual("Published", result.State);
        Assert.Null(result.LayerId);
        Assert.Equal(ServiceLayerPublishProgress.QueuedState, result.State);
        Assert.Equal(new ServiceLayerPublishJob("c1", "job-7", "county"), result.PendingJob);
        Assert.Contains("250,000 rows", result.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task QueuedPublish_IsFollowedUntilTheJobPublishesTheLayer()
    {
        var statuses = new Queue<string>([
            """{"success":true,"data":{"jobId":"job-7","status":"Processing","rowsMaterialized":100000,"rowsTotal":250000}}""",
            """{"success":true,"data":{"jobId":"job-7","status":"Completed","rowsMaterialized":250000,"rowsTotal":250000,"storageLayerId":42}}"""
        ]);
        var paths = new List<string>();
        var operation = new HonuaServerServiceLayerPublishOperation(CreateClient(request =>
        {
            paths.Add(request.RequestUri!.AbsolutePath);
            return Json(HttpStatusCode.OK, statuses.Dequeue());
        }));
        var seen = new List<ServiceLayerPublishResult>();
        var follow = new ServiceLayerPublishFollow(operation, progress => { seen.Add(progress); return Task.CompletedTask; })
        {
            PollInterval = TimeSpan.Zero
        };

        var final = await follow.RunAsync(
            ServiceLayerPublishProgress.Queued(new ServiceLayerPublishJob("c1", "job-7", "county"), 250_000), CancellationToken.None);

        Assert.Equal(["/api/v1/admin/connections/c1/layers/jobs/job-7", "/api/v1/admin/connections/c1/layers/jobs/job-7"], paths);
        Assert.Equal(ServiceLayerPublishProgress.PublishingState, seen[0].State);
        Assert.Contains("100,000 of 250,000 rows", seen[0].Detail, StringComparison.Ordinal);
        Assert.True(final.Succeeded);
        Assert.Equal("Published", final.State);
        Assert.Equal(42, final.LayerId);
        Assert.Null(final.PendingJob);
    }

    [Fact]
    public async Task FailedPublishJob_ShowsTheServerReason()
    {
        var operation = new HonuaServerServiceLayerPublishOperation(CreateClient(_ => Json(HttpStatusCode.OK, """
            {"success":true,"data":{"jobId":"job-7","status":"Failed","rowsMaterialized":10,"rowsTotal":250000,"errorMessage":"geometry column is missing"}}
            """)));

        var result = await operation.ReadPublishJobAsync(new ServiceLayerPublishJob("c1", "job-7", "county"));

        Assert.False(result.Succeeded);
        Assert.Null(result.PendingJob);
        Assert.Equal(ServiceLayerPublishProgress.FailedState, result.State);
        Assert.Contains("geometry column is missing", result.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MissingPublishJob_StopsFollowingWithoutInvitingARepublish()
    {
        var operation = new HonuaServerServiceLayerPublishOperation(CreateClient(_ => Json(HttpStatusCode.NotFound, """
            {"success":false,"message":"Job not found"}
            """)));

        var result = await operation.ReadPublishJobAsync(new ServiceLayerPublishJob("c1", "job-7", "county"));

        Assert.Null(result.PendingJob);
        Assert.Equal(ConsoleWriteOutcome.UnverifiedState, result.State);
        Assert.Contains("Do not publish the table again", result.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FileImportAndDiscovery_UseTheUploadTimeout()
    {
        var factory = new TimeoutRecordingFactory();
        var services = new ServiceCollection();
        services.AddSingleton<IHonuaServerBoundClientFactory>(factory);
        services.AddHonuaConsoleShell(new HonuaConsoleShellOptions { ServerBaseUrl = BaseAddress.AbsoluteUri });
        using var provider = services.BuildServiceProvider();
        var client = provider.GetRequiredService<IHonuaAdminOperateClient>();

        await client.PreviewImportFileAsync([1, 2, 3], "parcels.geojson", "binding");
        await client.ImportFileBoundAsync(new([1, 2, 3], "parcels.geojson", "parcels", null, null, null), "binding");
        await client.DiscoverExternalServiceAsync("https://source.example/rest/services");

        Assert.Equal(["/api/v1/admin/import/preview", "/api/v1/admin/import/upload", "/api/v1/admin/external-services/discover"], factory.Sent.Select(sent => sent.Path));
        Assert.All(factory.Sent, sent => Assert.True(sent.Timeout >= TimeSpan.FromMinutes(10), $"{sent.Path} timed out after {sent.Timeout}"));
    }

    [Fact]
    public async Task FileImportWithoutAResponse_PointsAtTheTableInsteadOfARetry()
    {
        var authority = new FixedAuthority();
        var operation = new HonuaServerConsoleFileImportOperation(
            CreateClient(_ => throw new TaskCanceledException("timed out")), authority);

        var result = await operation.ImportAsync(ImportParcels());

        Assert.Equal(ConsoleWriteOutcome.UnverifiedState, result.State);
        Assert.True(result.RequiresReconciliation);
        Assert.Contains("parcels", result.Detail, StringComparison.Ordinal);
        Assert.Contains("Publish a layer", result.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("import the file again.", result.Detail, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(HonuaAdminImportLoadMode.Append)]
    [InlineData(HonuaAdminImportLoadMode.Replace)]
    public async Task ImportIntoAnExistingTableWithoutAResponse_PointsAtItsRecordedImports(HonuaAdminImportLoadMode loadMode)
    {
        var operation = new HonuaServerConsoleFileImportOperation(
            CreateClient(_ => throw new TaskCanceledException("timed out")), new FixedAuthority());

        var result = await operation.ImportAsync(ImportParcels() with { LoadMode = loadMode });

        Assert.Equal(ConsoleWriteOutcome.UnverifiedState, result.State);
        Assert.True(result.TargetExistedBefore);
        Assert.Contains("look under Imports for this file", result.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("the import finished; publish it", result.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FileImportBehindAGatewayTimeout_IsUnverifiedNotFailed()
    {
        var operation = new HonuaServerConsoleFileImportOperation(
            CreateClient(_ => new HttpResponseMessage(HttpStatusCode.GatewayTimeout) { Content = new StringContent("<html>504</html>") }),
            new FixedAuthority());

        var result = await operation.ImportAsync(ImportParcels());

        Assert.Equal(ConsoleWriteOutcome.UnverifiedState, result.State);
        Assert.True(result.RequiresReconciliation);
    }

    [Fact]
    public async Task FileImportQueuedByTheServer_IsReportedAsRunningInTheBackground()
    {
        var operation = new HonuaServerConsoleFileImportOperation(CreateClient(_ => Json(HttpStatusCode.Accepted, """
            {"jobId":"import-9","message":"File queued for background processing","statusUrl":"/api/v1/admin/import/jobs/import-9"}
            """)), new FixedAuthority());

        var result = await operation.ImportAsync(ImportParcels());

        Assert.False(result.Succeeded);
        Assert.Equal(ConsoleFileImportResult.QueuedState, result.State);
        Assert.True(result.RequiresReconciliation);
        Assert.Contains("import-9", result.Detail, StringComparison.Ordinal);
    }

    private static ConsoleFileImportCommand ImportParcels() => new()
    {
        FileContent = [1, 2, 3],
        FileName = "parcels.geojson",
        TableName = "parcels",
        AuthorityBinding = FixedAuthority.Binding
    };

    private static HttpResponseMessage Json(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static IHonuaAdminOperateClient CreateClient(Func<HttpRequestMessage, HttpResponseMessage> responder) =>
        new HonuaAdminOperateHttpClient(new HttpClient(new StubHandler(responder)) { BaseAddress = BaseAddress },
            new HonuaAdminOperateClientOptions(BaseAddress, "test-key"));

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }

    private sealed class FixedAuthority : IConsoleAuthorityBindingValidator
    {
        public const string Binding = "https://honua.test/|operator|1";

        public Task<string?> CaptureAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(Binding);

        public Task<bool> IsCurrentAsync(string binding, CancellationToken cancellationToken = default) =>
            Task.FromResult(binding == Binding);
    }

    private sealed class TimeoutRecordingFactory : IHonuaServerBoundClientFactory
    {
        private readonly List<(string Path, TimeSpan Timeout)> _sent = [];

        public IReadOnlyList<(string Path, TimeSpan Timeout)> Sent => _sent;

        public HttpClient CreateServerBoundClient(Uri baseUri, TimeSpan? timeout = null) => Create(baseUri, timeout);

        public HttpClient CreatePublicClient(Uri baseUri, TimeSpan? timeout = null) => Create(baseUri, timeout);

        private HttpClient Create(Uri baseUri, TimeSpan? timeout)
        {
            var effective = timeout ?? TimeSpan.FromSeconds(30);
            return new HttpClient(new StubHandler(request =>
            {
                _sent.Add((request.RequestUri!.AbsolutePath, effective));
                return Json(HttpStatusCode.OK, """{"success":true,"featureCount":3,"tableName":"parcels"}""");
            }))
            { BaseAddress = baseUri, Timeout = effective };
        }
    }
}
