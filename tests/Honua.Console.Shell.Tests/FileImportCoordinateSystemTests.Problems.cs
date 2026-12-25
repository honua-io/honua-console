using System.Net;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.Shell.Tests;

public sealed partial class FileImportCoordinateSystemTests
{
    private const string RowProblem = """
        {"type":"https://honua.io/problems/admin","title":"Unprocessable Entity","status":422,
         "detail":"Every row failed validation.","code":"import.all_rows_failed","errors":[
         {"code":"import.geometry_missing","severity":"error","path":"/features/3","message":"Feature has no geometry.","fieldId":"geometry"},
         {"code":"import.warning","severity":"warning","message":"2 records were skipped."}]}
        """;

    [Fact]
    public async Task ImportProblemKeepsItsReasonRowsAndWarnings()
    {
        var result = await ImportAnswering(HttpStatusCode.UnprocessableEntity, RowProblem);

        Assert.False(result.Succeeded);
        Assert.Equal("Rejected", result.State);
        Assert.Equal("Every row failed validation.", result.Detail);
        var error = Assert.Single(result.ValidationErrors);
        Assert.Equal("Feature index 3, geometry — import.geometry_missing: Feature has no geometry.", error);
        Assert.Equal("2 records were skipped.", Assert.Single(result.Warnings));
        Assert.False(result.RequiresReconciliation);
    }

    [Fact]
    public async Task ImportProblemWithoutASummaryListsItsReasonOnce()
    {
        var result = await ImportAnswering(HttpStatusCode.UnprocessableEntity, """{"errors":{"name":["Name is required."]}}""");

        Assert.DoesNotContain("Name is required.", result.Detail, StringComparison.Ordinal);
        Assert.Contains("Name is required.", Assert.Single(result.ValidationErrors), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(HttpStatusCode.Conflict, "Conflict", "The target table is owned by another dataset.")]
    [InlineData(HttpStatusCode.RequestEntityTooLarge, "Rejected", "GeoJSON files are limited to 1,000 bytes.")]
    public async Task ImportProblemIsADefiniteOutcomeWithTheServerReason(HttpStatusCode status, string state, string detail)
    {
        var problem = $$"""{"title":"Refused","status":{{(int)status}},"detail":"{{detail}}","code":"import.refused"}""";

        var result = await ImportAnswering(status, problem);

        Assert.False(result.Succeeded);
        Assert.Equal(state, result.State);
        Assert.Equal(detail, result.Detail);
        Assert.NotEqual(ConsoleWriteOutcome.UnverifiedState, result.State);
        Assert.Empty(result.ValidationErrors);
    }

    [Theory]
    [InlineData(HttpStatusCode.RequestTimeout)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.GatewayTimeout)]
    public async Task AnErrorThatCanFollowAStartedImportIsNotCalledAFailedImport(HttpStatusCode status)
    {
        var result = await ImportAnswering(status, $$"""{"title":"Error","status":{{(int)status}},"detail":"Import failed"}""");

        Assert.Equal(ConsoleWriteOutcome.UnverifiedState, result.State);
        Assert.True(result.RequiresReconciliation);
    }

    [Fact]
    public async Task AServerFaultLeavesTheImportOpenAndKeepsTheReason()
    {
        var result = await ImportAnswering(HttpStatusCode.InternalServerError,
            """{"title":"Error","status":500,"detail":"The database is out of space (53100).","code":"import.server_fault"}""");

        Assert.Equal(ConsoleWriteOutcome.UnverifiedState, result.State);
        Assert.Contains("The database is out of space (53100).", result.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StoredRowsWithoutALayerRefreshAreNotCalledAFailedImport()
    {
        var result = await ImportAnswering(HttpStatusCode.InternalServerError,
            """{"title":"Error","status":500,"detail":"The rows were imported, but a layer could not be refreshed.","code":"import.published_layer_not_refreshed"}""");

        Assert.Equal(ConsoleFileImportResult.LayerNotRefreshedState, result.State);
        Assert.Equal("The rows were imported, but a layer could not be refreshed.", result.Detail);
        Assert.True(result.RequiresReconciliation);
    }

    [Fact]
    public async Task AnImportRefusedBeforeItStartedCanBeTriedAgain()
    {
        var result = await ImportAnswering(HttpStatusCode.ServiceUnavailable, """{"title":"Error","status":503,"detail":"Background import requires shared file storage."}""");

        Assert.False(result.Succeeded);
        Assert.False(result.RequiresReconciliation);
    }

    private static async Task<ConsoleFileImportResult> ImportAnswering(HttpStatusCode status, string problem)
    {
        using var handler = new ImportHandler { Status = status, RawResponse = problem, MediaType = "application/problem+json" };
        using var http = new HttpClient(handler);
        using var client = Client(http);
        return await new HonuaServerConsoleFileImportOperation(client, new Authority()).ImportAsync(Command(null, null));
    }
}
