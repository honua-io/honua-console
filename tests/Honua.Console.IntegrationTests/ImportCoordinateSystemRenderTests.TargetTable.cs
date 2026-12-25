using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Microsoft.AspNetCore.Components.Forms;

namespace Honua.Console.IntegrationTests;

public sealed partial class ImportCoordinateSystemRenderTests
{
    [Fact]
    public void ChosenFileNamesTheTableAndShowsWhereItIsStored()
    {
        using var context = new BunitContext();
        Register(context);
        var page = context.Render<OperateImportFilePage>();

        page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText("parks", "parks.gpkg"));

        page.WaitForAssertion(() => Assert.Equal("parks", page.Find("[data-import-table-name]").GetAttribute("value")));
        Assert.Equal("Will be stored as honua_data.imported_parks", page.Find("[data-import-stored-as]").TextContent);
        Assert.DoesNotContain(page.FindAll("input"), input => input.GetAttribute("placeholder") is "parcels" or "public");
        Assert.Contains(page.FindAll("input"), input => input.GetAttribute("placeholder") == "honua_data (default)");
        Assert.DoesNotContain("new PostGIS table", page.Markup);
    }

    [Fact]
    public void SuccessShowsTheStoredTableAndLinksItsReport()
    {
        using var context = new BunitContext();
        var import = Register(context);
        import.Outcome = import.Outcome with { Schema = "honua_data", PhysicalTableName = "imported_parks", ReportId = "rpt-7" };
        var page = context.Render<OperateImportFilePage>();
        page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText("parks", "parks.gpkg"));
        page.WaitForAssertion(() => Assert.Single(page.FindAll("[data-import-coordinate-system]")));

        page.Find("button.console-button").Click();

        page.WaitForAssertion(() => Assert.Equal("honua_data.imported_parks", page.Find("[data-imported-stored-table]").TextContent));
        Assert.EndsWith("/operate/data/imports/rpt-7", page.Find("[data-import-report-link]").GetAttribute("href"));
    }

    [Theory]
    [InlineData(HonuaAdminImportLoadMode.CreateOnly, "[data-import-check-tables]")]
    [InlineData(HonuaAdminImportLoadMode.Append, "[data-import-check-datasets]")]
    public void UnconfirmedImportLinksToWhereItCanBeChecked(HonuaAdminImportLoadMode loadMode, string link)
    {
        using var context = new BunitContext();
        Register(context).Outcome = ConsoleFileImportResult.Unverified("parks", loadMode);
        var page = context.Render<OperateImportFilePage>();
        page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText("parks", "parks.gpkg"));
        page.WaitForAssertion(() => Assert.Single(page.FindAll("[data-import-coordinate-system]")));

        page.Find("button.console-button").Click();

        page.WaitForAssertion(() => Assert.Single(page.FindAll(link)));
        Assert.Single(page.FindAll("[data-import-check-tables], [data-import-check-datasets]"));
    }

    [Fact]
    public void StoredRowsWithoutALayerRefreshAreShownAsImported()
    {
        using var context = new BunitContext();
        Register(context).Outcome = ConsoleFileImportResult.LayerNotRefreshed("parks", "The rows were imported, but a layer could not be refreshed.");
        var page = context.Render<OperateImportFilePage>();
        page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText("parks", "parks.gpkg"));
        page.WaitForAssertion(() => Assert.Single(page.FindAll("[data-import-coordinate-system]")));

        page.Find("button.console-button").Click();

        page.WaitForAssertion(() => Assert.Contains("Rows imported, layer not refreshed", page.Find("[data-import-result-state]").TextContent, StringComparison.Ordinal));
        Assert.Contains("console-state-warning", page.Find("[data-import-result-state]").ClassList);
        Assert.True(page.FindAll("button.console-button").Single(button => button.TextContent.Contains("Import file", StringComparison.Ordinal)).HasAttribute("disabled"));
    }

    [Fact]
    public void ExistingTableAsksToReplaceOrAppendAndSendsTheChoice()
    {
        using var context = new BunitContext();
        var import = Register(context);
        var imported = import.Outcome;
        import.Outcome = ConsoleFileImportResult.TargetExists("parks");
        var page = context.Render<OperateImportFilePage>();
        page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText("parks", "parks.gpkg"));
        page.WaitForAssertion(() => Assert.Single(page.FindAll("[data-import-coordinate-system]")));

        page.Find("button.console-button").Click();

        page.WaitForAssertion(() => Assert.Single(page.FindAll("[data-import-target-exists]")));
        Assert.Equal(HonuaAdminImportLoadMode.CreateOnly, import.Command!.LoadMode);
        Assert.DoesNotContain(page.FindAll("a"), link => link.TextContent == "Publish this table");
        import.Outcome = imported;
        page.FindAll("[data-import-target-exists] button").Single(button => button.TextContent == "Replace its rows").Click();
        page.WaitForAssertion(() => Assert.Equal(HonuaAdminImportLoadMode.Replace, import.Command!.LoadMode));
        page.WaitForAssertion(() => Assert.Empty(page.FindAll("[data-import-target-exists]")));
    }

    [Fact]
    public void AssumedWgs84ImportsWithoutASearch()
    {
        using var context = new BunitContext();
        var import = Register(context);
        import.System = new()
        {
            DetectedSrid = 4326,
            EffectiveSourceSrid = 4326,
            StoredSrid = 4326,
            DetectionMethod = "assumed",
            DetectedCrs = new() { Code = 4326, Name = "WGS 84" }
        };
        var page = context.Render<OperateImportFilePage>();
        page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText("lon,lat", "points.gpkg"));
        page.WaitForAssertion(() => Assert.Contains("Assumed: EPSG:4326", page.Find("[data-import-detected-system]").TextContent));

        page.FindAll("button").Single(button => button.TextContent.Trim() == "Import file").Click();

        page.WaitForAssertion(() => Assert.NotNull(import.Command));
        Assert.Null(import.Command!.SourceSrid);
        Assert.Equal(4326, import.Command.ExpectedSourceSrid);
    }
}
