using System.Text.Json;
using Bunit;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Tests;

public sealed class ProposalApprovalReadabilityTests
{
    private const string ParksGeoJson =
        """{"type":"FeatureCollection","features":[{"type":"Feature","properties":{"name":"Park 0","acres":12.5,"kind":"beach"},"geometry":{"type":"Point","coordinates":[-157.85,21.3]}},{"type":"Feature","properties":{"name":"Park 1","acres":3.2,"kind":"playground"},"geometry":{"type":"Point","coordinates":[-157.84,21.305]}}]}""";

    [Fact]
    public void AgentImportReview_ShowsFieldsRowsCountAndCrs_AndKeepsRawArgumentsInTechnicalDetails()
    {
        var detail = MapServerDetail(IngestProposalWire());
        using var context = new BunitContext();
        context.Services.AddSingleton<IConsoleProposalsClient>(new SingleDetailClient(detail));
        context.SetRendererInfo(new RendererInfo("Server", isInteractive: true));

        var panel = context.Render<ProposalApprovalPanel>(parameters => parameters.Add(c => c.ProposalId, detail.ProposalId));

        panel.WaitForAssertion(() =>
        {
            var preview = panel.Find("[data-proposal-import-preview]");
            Assert.Contains("parks", preview.TextContent, StringComparison.Ordinal);
            Assert.Equal("2", panel.Find("[data-import-preview-row-count]").TextContent.Trim());
            Assert.Contains("EPSG:4326", panel.Find("[data-import-preview-crs]").TextContent, StringComparison.Ordinal);
            var fields = panel.FindAll("[data-import-preview-field]").Select(field => field.TextContent.Trim()).ToArray();
            Assert.Contains(fields, field => field.Contains("acres", StringComparison.Ordinal) && field.Contains("number", StringComparison.Ordinal));
            Assert.Contains(fields, field => field.Contains("geometry", StringComparison.Ordinal) && field.Contains("Point", StringComparison.Ordinal));
            Assert.Contains("playground", panel.Find("[data-import-preview-rows]").TextContent, StringComparison.Ordinal);

            Assert.DoesNotContain("arguments:", preview.TextContent, StringComparison.Ordinal);
            var technical = panel.Find("[data-proposal-technical-details]");
            Assert.Contains("arguments:", technical.TextContent, StringComparison.Ordinal);
            var payload = panel.Find("[data-proposal-execution-payload]").TextContent;
            Assert.Contains("\"arguments\": \"{", payload, StringComparison.Ordinal);
            Assert.DoesNotContain("\"name\": \"Park 0\"", payload, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void AgentFolderCreation_IsLabelledAsFolderChangeNotAccess()
    {
        var detail = MapServerDetail(
            """{"proposalId":"proposal-folder","kind":"AdminConfigChange","status":"AwaitingApproval","operationId":"folder.create","summary":"Create folder: name \"agent_folder\".","diff":["Target operation: POST /api/v1/admin/folders"],"dryRun":[],"riskLevel":"Medium","blockingReasons":[],"warnings":[],"createdAt":"2026-12-09T05:50:00Z","updatedAt":"2026-12-09T05:50:00Z"}""");
        using var context = new BunitContext();
        context.Services.AddSingleton<IConsoleProposalsClient>(new SingleDetailClient(detail));
        context.SetRendererInfo(new RendererInfo("Server", isInteractive: true));

        var panel = context.Render<ProposalApprovalPanel>(parameters => parameters.Add(c => c.ProposalId, detail.ProposalId));

        panel.WaitForAssertion(() =>
        {
            Assert.Contains("Folder / catalog change", panel.Markup, StringComparison.Ordinal);
            Assert.DoesNotContain("Access / config", panel.Markup, StringComparison.Ordinal);
        });
        Assert.NotEqual("Access / config", ApprovalTicketPresentation.Label(ApprovalTicketType.AccessConfig));
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("1")]
    [InlineData("""{"features":[1]}""")]
    [InlineData("""{"features":[{"properties":[]}]}""")]
    [InlineData("""{"features":[{"geometry":7,"properties":{}}]}""")]
    [InlineData("not json")]
    public void AgentImportReview_MalformedGeoJsonStillOpensWithoutAPreview(string data)
    {
        Assert.Null(AgentImportPreview.FromExecutionPayload(IngestPayload(GeoJsonArguments(data))));

        var detail = MapServerDetail(IngestProposalWire(GeoJsonArguments(data)));
        Assert.Null(detail.ImportPreview);
        Assert.False(string.IsNullOrWhiteSpace(detail.ExecutionPayload));
    }

    [Theory]
    [InlineData("""{"toolName":"honua_ingest_dataset","arguments":"[]"}""")]
    [InlineData("""{"toolName":"honua_ingest_dataset","arguments":7}""")]
    [InlineData("""{"toolName":"honua_ingest_dataset","arguments":{"format":"geojson","data":7}}""")]
    [InlineData("[]")]
    public void AgentImportPreview_MalformedArgumentsHaveNoPreview(string payload) =>
        Assert.Null(AgentImportPreview.FromExecutionPayload(payload));

    [Fact]
    public void AgentImportPreview_KeepsFirstRowsFieldsAndCellsBounded()
    {
        var features = Enumerable.Range(0, 8).Select(row => new Dictionary<string, object?>
        {
            ["type"] = "Feature",
            ["geometry"] = new Dictionary<string, object?> { ["type"] = "Point", ["coordinates"] = new[] { 0.0, 0.0 } },
            ["properties"] = Enumerable.Range(0, 60).ToDictionary(
                column => $"field_{column:D2}",
                column => (object?)(column == 0 ? new string('x', 500) : $"r{row}c{column}")),
        });
        var data = JsonSerializer.Serialize(new Dictionary<string, object?> { ["type"] = "FeatureCollection", ["features"] = features });

        var preview = AgentImportPreview.FromExecutionPayload(IngestPayload(GeoJsonArguments(data)));

        Assert.NotNull(preview);
        Assert.Equal(8, preview.RowCount);
        Assert.Equal(AgentImportPreview.FirstRowLimit, preview.FirstRows.Count);
        Assert.Equal(AgentImportPreview.FieldLimit, preview.RowColumns.Count);
        Assert.Equal(60 - AgentImportPreview.FieldLimit, preview.OmittedFieldCount);
        Assert.All(preview.FirstRows, row => Assert.Equal(AgentImportPreview.FieldLimit, row.Count));
        Assert.All(preview.FirstRows.SelectMany(row => row), cell => Assert.True(cell.Length <= AgentImportPreview.CellTextLimit + 1));
    }

    [Fact]
    public void AgentImportPreview_CountsCsvRowsWithQuotedLineBreaks()
    {
        var arguments = new Dictionary<string, object?>
        {
            ["datasetName"] = "notes",
            ["format"] = "csv",
            ["data"] = "name,notes\n\"A\",\"line one\nline two\"\n\"B\",plain\n",
        };

        var preview = AgentImportPreview.FromExecutionPayload(IngestPayload(arguments));

        Assert.NotNull(preview);
        Assert.Equal(2, preview.RowCount);
        Assert.Equal(["name", "notes"], preview.RowColumns);
        Assert.Equal("line one\nline two", preview.FirstRows[0][1]);
        Assert.Equal("B", preview.FirstRows[1][0]);
    }

    [Theory]
    [InlineData("\"not-a-code\"", null, "Unknown")]
    [InlineData("2263", null, "EPSG:2263")]
    [InlineData(null, "urn:ogc:def:crs:EPSG::2263", "urn:ogc:def:crs:EPSG::2263")]
    public void AgentImportPreview_ReportsTheDeclaredCrsOrUnknown(string? sourceSridJson, string? geoJsonCrsName, string expected)
    {
        var crsMember = geoJsonCrsName is null ? string.Empty : $$$""","crs":{"type":"name","properties":{"name":"{{{geoJsonCrsName}}}"}}""";
        var arguments = GeoJsonArguments($$"""{"type":"FeatureCollection"{{crsMember}},"features":[]}""");
        if (sourceSridJson is not null)
        {
            arguments["sourceSrid"] = JsonDocument.Parse(sourceSridJson).RootElement.Clone();
        }

        var preview = AgentImportPreview.FromExecutionPayload(IngestPayload(arguments));

        Assert.NotNull(preview);
        Assert.Equal(expected, preview.Crs);
    }

    [Fact]
    public void AgentImportReview_TruncatesLongInlineDataInTechnicalDetails()
    {
        var bigData = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["type"] = "FeatureCollection",
            ["features"] = Enumerable.Range(0, 400).Select(index => new Dictionary<string, object?>
            {
                ["type"] = "Feature",
                ["properties"] = new Dictionary<string, object?> { ["name"] = $"Park {index}" },
                ["geometry"] = null,
            }),
        });

        var detail = MapServerDetail(IngestProposalWire(GeoJsonArguments(bigData)));

        Assert.NotNull(detail.ExecutionPayload);
        Assert.True(detail.ExecutionPayload.Length < 4_000, $"payload was {detail.ExecutionPayload.Length} characters");
        Assert.Contains("more characters", detail.ExecutionPayload, StringComparison.Ordinal);
    }

    private static Dictionary<string, object?> GeoJsonArguments(string data) => new()
    {
        ["datasetName"] = "parks",
        ["format"] = "geojson",
        ["data"] = data,
    };

    private static string IngestPayload(Dictionary<string, object?> arguments) =>
        JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["toolName"] = AgentImportPreview.IngestToolName,
            ["arguments"] = JsonSerializer.Serialize(arguments),
        });

    private static string IngestProposalWire() => IngestProposalWire(GeoJsonArguments(ParksGeoJson));

    private static string IngestProposalWire(Dictionary<string, object?> argumentValues)
    {
        var arguments = JsonSerializer.Serialize(argumentValues);
        var payload = JsonSerializer.Serialize(new Dictionary<string, string?>
        {
            ["toolName"] = AgentImportPreview.IngestToolName,
            ["arguments"] = arguments,
            ["tenantId"] = "public",
        });
        var wire = new Dictionary<string, object?>
        {
            ["proposalId"] = "proposal-import",
            ["kind"] = "DataImport",
            ["status"] = "AwaitingApproval",
            ["operationId"] = "agent.tool-call",
            ["summary"] = "Import into new table \"parks\" from inline GeoJSON data: 2 rows, 3 fields.",
            ["diff"] = new[] { $"tool: {AgentImportPreview.IngestToolName}", $"arguments: {arguments}" },
            ["dryRun"] = Array.Empty<string>(),
            ["executionPayload"] = payload,
            ["riskLevel"] = "Medium",
            ["blockingReasons"] = Array.Empty<string>(),
            ["warnings"] = Array.Empty<string>(),
            ["createdAt"] = "2026-12-09T05:50:00Z",
            ["updatedAt"] = "2026-12-09T05:50:00Z",
        };
        return JsonSerializer.Serialize(wire);
    }

    private static ConsoleProposalDetail MapServerDetail(string json) =>
        HttpConsoleProposalsClient.MapDetail(JsonSerializer.Deserialize(json, ProposalJsonContext.Default.ProposalDetailWire)!);

    private sealed class SingleDetailClient(ConsoleProposalDetail detail) : IConsoleProposalsClient
    {
        public IConsoleProposalsClient ForEnvironment(ConsoleEnvironmentProfile profile) => this;

        public Task<OperateSectionResult<IReadOnlyList<ConsoleProposalSummary>>> ListAsync(
            string? status = null, string? kind = null, string? requestedBy = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(OperateSectionResult<IReadOnlyList<ConsoleProposalSummary>>.Allowed([detail.ToSummary()]));

        public Task<OperateSectionResult<ConsoleProposalDetail>> GetAsync(string proposalId, CancellationToken cancellationToken = default) =>
            Task.FromResult(OperateSectionResult<ConsoleProposalDetail>.Allowed(detail));

        public Task<OperateSectionResult<ConsoleProposalDetail>> ApproveAsync(string proposalId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<OperateSectionResult<ConsoleProposalDetail>> RejectAsync(
            string proposalId, string reason, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
