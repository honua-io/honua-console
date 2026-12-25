using System.Net;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.IntegrationTests;

public sealed partial class AdminLongRunningWriteTests
{
    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "Table name must start with a letter.")]
    [InlineData(HttpStatusCode.RequestEntityTooLarge, "Shapefile files are parsed whole in memory and are limited to 104,857,600 bytes.")]
    [InlineData(HttpStatusCode.UnsupportedMediaType, "Preview requires a multipart/form-data request.")]
    [InlineData(HttpStatusCode.UnprocessableEntity, "The file has no geometry column.")]
    public async Task FileImportTheServerRefused_ShowsItsReasonAndIsNotUnverified(HttpStatusCode status, string reason)
    {
        var operation = new HonuaServerConsoleFileImportOperation(CreateClient(_ => Problem(status, reason)), new FixedAuthority());

        var result = await operation.ImportAsync(ImportParcels());

        Assert.False(result.Succeeded);
        Assert.NotEqual(ConsoleWriteOutcome.UnverifiedState, result.State);
        Assert.False(result.RequiresReconciliation);
        Assert.Null(result.PendingJobId);
        Assert.Contains(reason, result.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FileImportQueuedByTheServer_IsFollowedByItsJob()
    {
        var operation = new HonuaServerConsoleFileImportOperation(CreateClient(_ => Json(HttpStatusCode.Accepted, """
            {"jobId":"import-9","message":"File queued for background processing","statusUrl":"/api/v1/admin/import/jobs/import-9"}
            """)), new FixedAuthority());

        var result = await operation.ImportAsync(ImportParcels());

        Assert.Equal("import-9", result.PendingJobId);
        Assert.Equal(FixedAuthority.Binding, result.AuthorityBinding);
    }

    [Fact]
    public async Task QueuedImportThatStoredAnotherCoordinateSystem_IsNotReportedAsImported()
    {
        var result = await ReadJobAsync(_ => Json(HttpStatusCode.OK, """
            {"jobId":"import-9","status":2,"featuresProcessed":10,"tableName":"parcels","sourceSrid":4326,"storedSrid":4326,"reprojected":false}
            """), new ConsoleFileImportExpectation(2193, 2193));

        Assert.False(result.Succeeded);
        Assert.Equal(ConsoleFileImportResult.CoordinateSystemMismatchState, result.State);
        Assert.True(result.RequiresReconciliation);
    }

    [Fact]
    public async Task QueuedImportWhoseReceiptOmitsTheCoordinateSystems_IsUnverified()
    {
        var result = await ReadJobAsync(_ => Json(HttpStatusCode.OK, """
            {"jobId":"import-9","status":2,"featuresProcessed":10,"tableName":"parcels"}
            """), new ConsoleFileImportExpectation(2193, 2193));

        Assert.Equal(ConsoleWriteOutcome.UnverifiedState, result.State);
    }

    [Fact]
    public async Task QueuedImportWhoseReceiptOmitsTheReprojectionFlag_IsUnverified()
    {
        var result = await ReadJobAsync(_ => Json(HttpStatusCode.OK, """
            {"jobId":"import-9","status":2,"featuresProcessed":10,"tableName":"parcels","sourceSrid":2193,"storedSrid":2193}
            """), new ConsoleFileImportExpectation(2193, 2193));

        Assert.False(result.Succeeded);
        Assert.Equal(ConsoleWriteOutcome.UnverifiedState, result.State);
    }

    [Fact]
    public async Task ImportJobIsNotReadAfterTheUserOrEnvironmentChanged()
    {
        var reads = 0;
        var operation = new HonuaServerConsoleFileImportOperation(CreateClient(_ => { reads++; return Json(HttpStatusCode.OK, "{}"); }), new FixedAuthority());

        var result = await operation.ReadImportJobAsync(ConsoleFileImportResult.Queued("parcels", "import-9") with { AuthorityBinding = "https://honua.test/|another-operator|2" });

        Assert.Equal(0, reads);
        Assert.Equal(ConsoleWriteOutcome.UnverifiedState, result.State);
        Assert.Null(result.PendingJobId);
    }

    [Theory]
    [InlineData("import.published_layer_not_refreshed", ConsoleFileImportResult.LayerNotRefreshedState)]
    [InlineData("import.server_fault", ConsoleWriteOutcome.UnverifiedState)]
    public async Task ImportJobThatFailedAfterItsRowsWereStored_IsNotOfferedAgain(string code, string state)
    {
        var result = await ReadJobAsync(_ => Json(HttpStatusCode.OK,
            $$"""{"jobId":"import-9","status":"Failed","tableName":"parcels","errorCode":"{{code}}","errorMessage":"The rows were imported."}"""));

        Assert.Equal(state, result.State);
        Assert.Contains("The rows were imported.", result.Detail, StringComparison.Ordinal);
        Assert.True(result.RequiresReconciliation);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, "{}")]
    [InlineData(HttpStatusCode.OK, """{"jobId":"import-9","status":2,"tableName":"parcels"}""")]
    public async Task QueuedAppendThatEndsUnconfirmed_PointsAtTheRecordedImports(HttpStatusCode status, string body)
    {
        var operation = new HonuaServerConsoleFileImportOperation(CreateClient(request =>
            request.Method == HttpMethod.Get ? Json(status, body) : Json(HttpStatusCode.Accepted, """{"jobId":"import-9"}""")), new FixedAuthority());
        var queued = await operation.ImportAsync(ImportParcels() with { LoadMode = HonuaAdminImportLoadMode.Append, SourceSrid = 2193 });

        var result = await operation.ReadImportJobAsync(queued);

        Assert.Equal(ConsoleWriteOutcome.UnverifiedState, result.State);
        Assert.Contains("look under Imports for this file", result.Detail, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("1")]
    [InlineData("\"Processing\"")]
    public async Task ImportJobStillRunning_StaysPending(string status)
    {
        var result = await ReadJobAsync(_ => Json(HttpStatusCode.OK, $$"""{"jobId":"import-9","status":{{status}},"featuresProcessed":2500,"tableName":"parcels"}"""));

        Assert.Equal("import-9", result.PendingJobId);
        Assert.Equal(ConsoleFileImportResult.QueuedState, result.State);
        Assert.Contains("2,500", result.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ImportJobCompleted_ReportsTheImportedTable()
    {
        var result = await ReadJobAsync(_ => Json(HttpStatusCode.OK, """
            {"jobId":"import-9","status":2,"featuresProcessed":1200,"tableName":"parcels","physicalTableName":"parcels_1","schema":"imports","sourceSrid":2193,"storedSrid":2193,"reprojected":false}
            """));

        Assert.True(result.Succeeded);
        Assert.Null(result.PendingJobId);
        Assert.Equal(1200, result.FeatureCount);
        Assert.Equal("parcels_1", result.PhysicalTableName);
        Assert.False(result.RequiresReconciliation);
    }

    [Fact]
    public async Task ImportJobFailed_ShowsTheServersReason()
    {
        var result = await ReadJobAsync(_ => Json(HttpStatusCode.OK, """
            {"jobId":"import-9","status":"Failed","tableName":"parcels","errorMessage":"Feature 14 has an invalid ring."}
            """));

        Assert.False(result.Succeeded);
        Assert.Null(result.PendingJobId);
        Assert.False(result.RequiresReconciliation);
        Assert.Contains("Feature 14 has an invalid ring.", result.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ImportJobThatCanNoLongerBeRead_IsUnverifiedAndPointsAtTheTable()
    {
        var result = await ReadJobAsync(_ => Problem(HttpStatusCode.NotFound, "Import job not found"));

        Assert.Equal(ConsoleWriteOutcome.UnverifiedState, result.State);
        Assert.Null(result.PendingJobId);
        Assert.Contains("Publish a layer", result.Detail, StringComparison.Ordinal);
    }

    private static Task<ConsoleFileImportResult> ReadJobAsync(
        Func<HttpRequestMessage, HttpResponseMessage> responder, ConsoleFileImportExpectation? expected = null) =>
        new HonuaServerConsoleFileImportOperation(CreateClient(responder), new FixedAuthority())
            .ReadImportJobAsync(ConsoleFileImportResult.Queued("parcels", "import-9") with
            {
                AuthorityBinding = FixedAuthority.Binding,
                ExpectedCoordinates = expected
            });

    private static HttpResponseMessage Problem(HttpStatusCode status, string detail) =>
        new(status)
        {
            Content = new StringContent(
                $$"""{"type":"about:blank","title":"Request failed","status":{{(int)status}},"detail":"{{detail}}"}""",
                System.Text.Encoding.UTF8,
                "application/problem+json")
        };
}
