using System.Net;
using System.Text.Json;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.Shell.Tests;

public sealed partial class FileImportCoordinateSystemTests
{
    private const string TargetExistsProblem = """
        {"title":"Conflict","status":409,"code":"import.target_exists",
         "detail":"A table with this name already exists. Choose a new table name, or ask for the rows to be appended to it or to replace its rows."}
        """;

    [Fact]
    public async Task ExistingTableIsAChoiceNotAFailure()
    {
        var result = await ImportAnswering(HttpStatusCode.Conflict, TargetExistsProblem);

        Assert.Equal(ConsoleFileImportResult.TargetExistsState, result.State);
        Assert.False(result.Succeeded);
        Assert.False(result.RequiresReconciliation);
        Assert.Contains("'projected' already exists", result.Detail);
    }

    [Theory]
    [InlineData(HonuaAdminImportLoadMode.CreateOnly, null)]
    [InlineData(HonuaAdminImportLoadMode.Append, "Append")]
    [InlineData(HonuaAdminImportLoadMode.Replace, "Replace")]
    public async Task UploadStatesOnlyAChosenLoadMode(HonuaAdminImportLoadMode loadMode, string? field)
    {
        using var handler = new ImportHandler();
        using var http = new HttpClient(handler);
        using var client = Client(http);

        await new HonuaServerConsoleFileImportOperation(client, new Authority())
            .ImportAsync(Command(null, null) with { LoadMode = loadMode });

        Assert.Equal(field, handler.Fields.GetValueOrDefault("LoadMode"));
    }

    [Fact]
    public async Task OutcomeLinksTheSavedImportReport()
    {
        const string body = """
            {"success":true,"featureCount":2,"tableName":"projected","schema":"honua_data","physicalTableName":"imported_projected","sourceSrid":2193,"storedSrid":2193,"reprojected":false,
             "reportUrl":"/api/v1/admin/import/reports/rpt-7",
             "targetChange":{"loadMode":"Append","targetExisted":true,"rowsBefore":3,"rowsAfter":5}}
            """;
        using var handler = new ImportHandler { RawResponse = body };
        using var http = new HttpClient(handler);
        using var client = Client(http);

        var result = await new HonuaServerConsoleFileImportOperation(client, new Authority()).ImportAsync(Command(null, null));

        Assert.True(result.Succeeded);
        Assert.Equal("rpt-7", result.ReportId);
        Assert.Equal("honua_data.imported_projected", result.StoredTableName);
        Assert.Equal("Added 2 features to the existing table. It had 3 rows and now has 5 rows.", result.Detail);
    }

    [Fact]
    public void OutcomeWithoutATargetChangeSaysFeaturesWereImported() =>
        Assert.Equal("Imported 4 features. Publish it to make it a live layer.", ConsoleFileImportOutcomeText.Describe(4, null));

    [Fact]
    public void OutcomeForANewTableSaysItWasCreated() =>
        Assert.Equal("Created a new table with 4 features. Publish it to make it a live layer.",
            ConsoleFileImportOutcomeText.Describe(4, new HonuaAdminImportTargetChange { LoadMode = "CreateOnly", RowsAfter = 4 }));

    [Fact]
    public void OutcomeForAnAppendGivesTheRowCountsBeforeAndAfter() =>
        Assert.Equal("Added 4 features to the existing table. It had 1 row and now has 5 rows.",
            ConsoleFileImportOutcomeText.Describe(4, new HonuaAdminImportTargetChange { LoadMode = "Append", TargetExisted = true, RowsBefore = 1, RowsAfter = 5 }));

    [Fact]
    public void OutcomeForAReplaceSaysHowManyRowsWereReplaced() =>
        Assert.Equal("Replaced the table's 10 rows with 4 features.",
            ConsoleFileImportOutcomeText.Describe(4, new HonuaAdminImportTargetChange { LoadMode = "Replace", TargetExisted = true, RowsBefore = 10, RowsAfter = 4 }));

    [Theory]
    [InlineData("/api/v1/admin/import/reports/rpt-7", "rpt-7")]
    [InlineData("/api/v1/admin/import/reports/", null)]
    [InlineData("/api/v1/admin/import/reports/a/b", null)]
    [InlineData("https://elsewhere.example/reports/rpt-7", null)]
    [InlineData(null, null)]
    public void ReportIdComesOnlyFromTheServerReportRoute(string? reportUrl, string? expected) =>
        Assert.Equal(expected, ConsoleFileImportResult.ReportIdFrom(reportUrl));

    [Fact]
    public void BackgroundImportIntoAnExistingTableOffersTheSameChoice()
    {
        var job = new HonuaAdminImportJob
        {
            Status = JsonDocument.Parse("\"Failed\"").RootElement,
            ErrorCode = HonuaAdminImportProblemCodes.TargetExists,
            ErrorMessage = "The target table already exists."
        };

        var result = ConsoleFileImportJobProgress.From(ConsoleFileImportResult.Queued("parks", "job-1"), new(job, null));

        Assert.Equal(ConsoleFileImportResult.TargetExistsState, result.State);
        Assert.Equal("parks", result.TableName);
    }

    [Theory]
    [InlineData("parks.geojson", "parks")]
    [InlineData("City Parks 2026.csv", "city_parks_2026")]
    [InlineData("....gpkg", "imported_table")]
    [InlineData("2025-roads.gpkg", "t_2025_roads")]
    [InlineData("table.gpkg", "table_data")]
    public void TableNameComesFromTheFileName(string fileName, string expected) =>
        Assert.Equal(expected, ConsoleImportTableNaming.FromFileName(fileName));

    [Fact]
    public void LongFileNamesAreCutToTheServerLimit() =>
        Assert.Equal(63, ConsoleImportTableNaming.FromFileName(new string('a', 80) + ".csv").Length);

    [Theory]
    [InlineData("parks", null, "Will be stored as honua_data.imported_parks")]
    [InlineData("Parks-East", "operations", "Will be stored as operations.imported_parks_east")]
    [InlineData("a_table_name_long_enough_to_be_shortened", null, "Will be stored in honua_data under a shortened name that starts with imported_a_table_name_long_")]
    public void StoredNameMatchesTheServerNaming(string tableName, string? schema, string expected) =>
        Assert.Equal(expected, ConsoleImportTableNaming.Describe(tableName, schema));
}
