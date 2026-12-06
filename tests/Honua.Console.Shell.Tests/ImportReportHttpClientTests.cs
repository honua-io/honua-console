using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Honua.Console.Contracts;

namespace Honua.Console.Shell.Tests;

public sealed class ImportReportHttpClientTests
{
    private const string ReportJson = """
        {
          "reportId": "r-1",
          "dataset": { "table": "parcels", "physicalTable": "imported_parcels" },
          "sourceName": "parcels.csv",
          "outcome": "succeeded-with-issues",
          "startedAt": "2026-12-03T21:00:00Z",
          "rowsRead": 5, "rowsStored": 3, "rowsRejected": 2, "rowsRepaired": 1,
          "categories": { "invalid-geometry": 2 },
          "warnings": ["1 feature(s) had invalid geometry that was repaired."],
          "rejectedRowsTruncated": true
        }
        """;

    [Fact]
    public async Task ListReports_AsksForTheDatasetTableAndReadsTheNewestFirstList()
    {
        var handler = new Answer(HttpStatusCode.OK, $$"""{ "reports": [{{ReportJson}}] }""");
        var result = await Client(handler).ListReportsAsync(new HonuaImportDataset { Schema = "public", Table = "imported_parcels" });

        Assert.Null(result.Issue);
        var report = Assert.Single(result.Data!);
        Assert.Equal("r-1", report.ReportId);
        Assert.Equal(2, report.RowsRejected);
        Assert.Equal(5, report.RowsRead);
        Assert.Equal(2, report.Categories["invalid-geometry"]);
        Assert.True(report.RejectedRowsTruncated);
        Assert.Equal("https://server/honua/api/v1/admin/import/reports?table=imported_parcels&schema=public",
            handler.Requests.Single().RequestUri!.AbsoluteUri);
    }

    [Fact]
    public async Task ListReports_OnAServerWithoutTheRoute_ReportsNotFound()
    {
        var result = await Client(new Answer(HttpStatusCode.NotFound, "")).ListReportsAsync(new HonuaImportDataset { Table = "parcels" });

        Assert.Equal(404, result.Issue!.StatusCode);
    }

    [Fact]
    public async Task ListRows_ReadsSourceRowsReasonsAndFields()
    {
        var handler = new Answer(HttpStatusCode.OK, """
            { "rows": [ { "entry": 2, "sourceRow": 3, "featureId": "c", "category": "missing-required",
                          "action": "rejected", "reason": "A required value is missing.", "field": "owner" } ],
              "offset": 100, "limit": 100, "total": 101 }
            """);
        var page = (await Client(handler).ListRowsAsync(new() { ReportId = "r 1", Offset = 100, Limit = 100 })).Data!;

        var row = Assert.Single(page.Rows);
        Assert.Equal(3, row.SourceRow);
        Assert.Equal("owner", row.Field);
        Assert.Equal("rejected", row.Action);
        Assert.Equal(101, page.Total);
        Assert.EndsWith("/import/reports/r%201/rows?offset=100&limit=100", handler.Requests.Single().RequestUri!.AbsoluteUri);
    }

    [Fact]
    public async Task DownloadRejectedRows_KeepsTheServerFileNameTypeAndTruncation()
    {
        var handler = new Answer(HttpStatusCode.OK, "a,wkt,_honua_row\n1,POINT(0 0),3\n", "text/csv")
        {
            Disposition = "attachment; filename*=UTF-8''parcels-rejected-rows.csv",
            Truncated = true
        };
        var file = (await Client(handler).DownloadRejectedRowsAsync("r-1")).Data!;

        Assert.Equal("parcels-rejected-rows.csv", file.FileName);
        Assert.Equal("text/csv", file.ContentType);
        Assert.True(file.Truncated);
        Assert.StartsWith("a,wkt", Encoding.UTF8.GetString(file.Content), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(HttpStatusCode.NoContent, null)]
    [InlineData(HttpStatusCode.Forbidden, 403)]
    public async Task Acknowledge_PostsAndKeepsTheRefusalStatus(HttpStatusCode status, int? issueStatus)
    {
        var handler = new Answer(status, "");
        var result = await Client(handler).AcknowledgeAsync("r-1");

        Assert.Equal(issueStatus, result.Issue?.StatusCode);
        Assert.Equal(HttpMethod.Post, handler.Requests.Single().Method);
        Assert.EndsWith("/import/reports/r-1/acknowledge", handler.Requests.Single().RequestUri!.AbsolutePath, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ListAttention_ReadsTheCallersOwnMarker()
    {
        var handler = new Answer(HttpStatusCode.OK, """
            { "items": [ { "reportId": "r-1", "dataset": { "table": "parcels" }, "outcome": "failed",
                           "title": "Import into parcels failed", "summary": "The file is empty.", "runByCaller": true } ] }
            """);
        var item = Assert.Single((await Client(handler).ListAttentionAsync()).Data!);

        Assert.True(item.RunByCaller);
        Assert.Equal("Import into parcels failed", item.Title);
        Assert.EndsWith("/api/v1/admin/import/attention", handler.Requests.Single().RequestUri!.AbsolutePath, StringComparison.Ordinal);
    }

    private static HonuaImportReportHttpClient Client(Answer handler) =>
        new(new HttpClient(handler), new HonuaAdminOperateClientOptions(new Uri("https://server/honua")));

    private sealed class Answer(HttpStatusCode status, string body, string mediaType = "application/json") : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        public string? Disposition { get; init; }

        public bool Truncated { get; init; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            var response = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, mediaType) };
            if (Disposition is not null) response.Content.Headers.ContentDisposition = ContentDispositionHeaderValue.Parse(Disposition);
            if (Truncated) response.Headers.Add("X-Honua-Rejected-Rows-Truncated", "true");
            return Task.FromResult(response);
        }
    }
}
