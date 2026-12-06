using System.Net;
using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Components.Operate;
using Honua.Console.Shell.Pages;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Tests.Components;

public sealed class ImportReportComponentTests : ConsoleComponentTestBase
{
    private const string DownloadModule = "./_content/Honua.Console.Shell/console-file-download.js";

    private readonly ReportClient _client = new();

    public ImportReportComponentTests() => Services.AddSingleton<IHonuaImportReportClient>(_client);

    [Fact]
    public void DatasetImports_ShowsCountsReasonsAndSourceRowsOfTheNewestReport()
    {
        var section = RenderDataset();

        section.WaitForAssertion(() => Assert.NotEmpty(section.FindAll("[data-import-row]")));
        Assert.Equal("imported_parcels", _client.LastDataset!.Table);
        Assert.Equal(2, section.FindAll("[data-import-report-choice]").Count);
        var counts = section.Find("[data-import-counts]").TextContent;
        Assert.Contains("5", counts, StringComparison.Ordinal);
        Assert.Contains("Rows rejected", counts, StringComparison.Ordinal);
        var row = section.Find("[data-import-row]").TextContent;
        Assert.Contains("3", row, StringComparison.Ordinal);
        Assert.Contains("A required value is missing.", row, StringComparison.Ordinal);
        Assert.Contains("owner", row, StringComparison.Ordinal);
        Assert.Contains("repaired", section.Find("[data-import-warnings]").TextContent, StringComparison.Ordinal);
        Assert.NotNull(section.Find("[data-import-download-truncated]"));
    }

    [Fact]
    public void DatasetImports_OnAServerWithoutImportReports_RendersNothing()
    {
        _client.Reports = HonuaAdminEndpointResult<HonuaImportReport[]>.FromIssue(
            AdminEndpointIssueFactory.CreateIssue("GET reports", HttpStatusCode.NotFound));

        var section = RenderDataset();

        section.WaitForAssertion(() => Assert.True(_client.ListCalls > 0));
        Assert.Equal(string.Empty, section.Markup.Trim());
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "Permission required")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "Temporarily unavailable")]
    public void DatasetImports_WhenTheReportsReadFails_ShowsTheSharedStatusPanel(HttpStatusCode status, string title)
    {
        _client.Reports = HonuaAdminEndpointResult<HonuaImportReport[]>.FromIssue(
            AdminEndpointIssueFactory.CreateIssue("GET reports", status));

        var section = RenderDataset();

        section.WaitForAssertion(() => Assert.NotEmpty(section.FindAll(".operate-status-panel")));
        Assert.Contains(title, section.Find(".operate-status-panel").TextContent, StringComparison.Ordinal);
        Assert.Empty(section.FindAll("[data-import-reports]"));
    }

    [Fact]
    public void DatasetImports_SelectingAnOlderReportShowsIt_AndCleanImportsOfferNoDownload()
    {
        var section = RenderDataset();
        section.WaitForAssertion(() => Assert.NotEmpty(section.FindAll("[data-import-download]")));

        section.FindAll("[data-import-report-choice]")[1].Click();

        section.WaitForAssertion(() => Assert.Contains("clean.csv", section.Find("[data-import-report]").TextContent, StringComparison.Ordinal));
        Assert.Empty(section.FindAll("[data-import-download]"));
    }

    [Fact]
    public void DownloadRejectedRows_SavesTheServerFileThroughTheBrowser()
    {
        var module = JSInterop.SetupModule(DownloadModule);
        var save = module.SetupVoid("save", _ => true);
        var section = RenderDataset();
        section.WaitForAssertion(() => Assert.NotEmpty(section.FindAll("[data-import-download]")));

        section.Find("[data-import-download]").Click();

        section.WaitForAssertion(() => Assert.Single(save.Invocations));
        Assert.Equal("parcels-rejected-rows.csv", save.Invocations.Single().Arguments[0]);
        Assert.Equal("r-new", _client.DownloadedReportId);
    }

    [Fact]
    public void Attention_PutsTheCallersImportsFirstAndAcknowledgeRemovesTheItem()
    {
        var queue = Render<ConsoleHomeImportAttention>();
        queue.WaitForAssertion(() => Assert.Equal(2, queue.FindAll("[data-import-attention-item]").Count));

        var items = queue.FindAll("[data-import-attention-item]");
        Assert.Contains("Import into roads failed", items[0].TextContent, StringComparison.Ordinal);
        Assert.Contains("You ran this import", items[0].TextContent, StringComparison.Ordinal);
        Assert.EndsWith("/operate/data/imports/r-mine", items[0].QuerySelector("a")!.GetAttribute("href"), StringComparison.Ordinal);

        items[0].QuerySelector("[data-import-acknowledge]")!.Click();

        queue.WaitForAssertion(() => Assert.Single(queue.FindAll("[data-import-attention-item]")));
        Assert.Equal("r-mine", _client.AcknowledgedReportId);
    }

    [Fact]
    public void Attention_AReadOnlyCallerKeepsTheItemAndIsToldWhy()
    {
        _client.Acknowledgement = HonuaAdminEndpointResult<bool>.FromIssue(
            AdminEndpointIssueFactory.CreateIssue("POST acknowledge", HttpStatusCode.Forbidden));
        var queue = Render<ConsoleHomeImportAttention>();
        queue.WaitForAssertion(() => Assert.NotEmpty(queue.FindAll("[data-import-acknowledge]")));

        queue.Find("[data-import-acknowledge]").Click();

        queue.WaitForAssertion(() => Assert.NotNull(queue.Find("[data-import-acknowledge-refused]")));
        Assert.Equal(2, queue.FindAll("[data-import-attention-item]").Count);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Forbidden)]
    public void Attention_WithoutTheRouteOrAdminAccess_RendersNothing(HttpStatusCode status)
    {
        _client.Attention = HonuaAdminEndpointResult<HonuaImportAttentionItem[]>.FromIssue(
            AdminEndpointIssueFactory.CreateIssue("GET attention", status));

        var queue = Render<ConsoleHomeImportAttention>();

        queue.WaitForAssertion(() => Assert.True(_client.AttentionCalls > 0));
        Assert.Equal(string.Empty, queue.Markup.Trim());
    }

    [Fact]
    public void ReportPage_ShowsTheReportAndItsRows()
    {
        var page = Render<OperateImportReportPage>(p => p.Add(x => x.ReportId, "r-new"));

        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("[data-import-row]")));
        Assert.Contains("parcels", page.Find("h1").TextContent, StringComparison.Ordinal);
        Assert.Contains("Succeeded with issues", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void ReportPage_ForAMissingReport_SaysSo()
    {
        var page = Render<OperateImportReportPage>(p => p.Add(x => x.ReportId, "gone"));

        page.WaitForAssertion(() => Assert.Contains("not found", page.Markup, StringComparison.OrdinalIgnoreCase));
    }

    private IRenderedComponent<DatasetImportReports> RenderDataset() =>
        Render<DatasetImportReports>(p => p.Add(x => x.Table, "imported_parcels").Add(x => x.Schema, "public"));

    // An import that rejected rows also repaired one; a clean import did neither.
    private static HonuaImportReport Report(string id, string source, long rejected) => new()
    {
        ReportId = id,
        Dataset = new() { Table = "parcels", PhysicalTable = "imported_parcels" },
        SourceName = source,
        Outcome = rejected > 0 ? "succeeded-with-issues" : "succeeded",
        RowsRead = 5,
        RowsStored = 5 - rejected,
        RowsRejected = rejected,
        RowsRepaired = rejected > 0 ? 1 : 0,
        Warnings = rejected > 0 ? new[] { "1 feature had invalid geometry that was repaired." } : [],
        RejectedRowsTruncated = rejected > 0
    };

    private sealed class ReportClient : IHonuaImportReportClient
    {
        public HonuaAdminEndpointResult<HonuaImportReport[]> Reports { get; set; } =
            HonuaAdminEndpointResult<HonuaImportReport[]>.FromData([Report("r-new", "parcels.csv", 2), Report("r-old", "clean.csv", 0)]);

        public HonuaAdminEndpointResult<HonuaImportAttentionItem[]> Attention { get; set; } =
            HonuaAdminEndpointResult<HonuaImportAttentionItem[]>.FromData([
                new() { ReportId = "r-other", Title = "Import into parcels needs a look", Summary = "2 rows rejected." },
                new() { ReportId = "r-mine", Title = "Import into roads failed", Summary = "The file is empty.", RunByCaller = true }]);

        public HonuaAdminEndpointResult<bool> Acknowledgement { get; set; } = HonuaAdminEndpointResult<bool>.FromData(true);

        public HonuaImportDataset? LastDataset { get; private set; }

        public int ListCalls { get; private set; }

        public int AttentionCalls { get; private set; }

        public string? DownloadedReportId { get; private set; }

        public string? AcknowledgedReportId { get; private set; }

        public Task<HonuaAdminEndpointResult<HonuaImportReport[]>> ListReportsAsync(HonuaImportDataset dataset, CancellationToken cancellationToken = default)
        {
            LastDataset = dataset;
            ListCalls++;
            return Task.FromResult(Reports);
        }

        public Task<HonuaAdminEndpointResult<HonuaImportReport>> GetReportAsync(string reportId, CancellationToken cancellationToken = default) =>
            Task.FromResult(reportId == "r-new"
                ? HonuaAdminEndpointResult<HonuaImportReport>.FromData(Reports.Data![0])
                : HonuaAdminEndpointResult<HonuaImportReport>.FromIssue(AdminEndpointIssueFactory.CreateIssue("GET report", HttpStatusCode.NotFound)));

        public Task<HonuaAdminEndpointResult<HonuaImportReportRowPage>> ListRowsAsync(HonuaImportReportRowRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(HonuaAdminEndpointResult<HonuaImportReportRowPage>.FromData(request.ReportId == "r-new"
                ? new HonuaImportReportRowPage
                {
                    Rows = [new() { Entry = 1, SourceRow = 3, Action = "rejected", Category = "missing-required", Reason = "A required value is missing.", Field = "owner" }],
                    Total = 1
                }
                : new HonuaImportReportRowPage()));

        public Task<HonuaAdminEndpointResult<HonuaRejectedRowsFile>> DownloadRejectedRowsAsync(string reportId, CancellationToken cancellationToken = default)
        {
            DownloadedReportId = reportId;
            return Task.FromResult(HonuaAdminEndpointResult<HonuaRejectedRowsFile>.FromData(
                new HonuaRejectedRowsFile { FileName = "parcels-rejected-rows.csv", ContentType = "text/csv", Content = [1, 2], Truncated = true }));
        }

        public Task<HonuaAdminEndpointResult<bool>> AcknowledgeAsync(string reportId, CancellationToken cancellationToken = default)
        {
            AcknowledgedReportId = reportId;
            return Task.FromResult(Acknowledgement);
        }

        public Task<HonuaAdminEndpointResult<HonuaImportAttentionItem[]>> ListAttentionAsync(CancellationToken cancellationToken = default)
        {
            AttentionCalls++;
            return Task.FromResult(Attention);
        }
    }
}
