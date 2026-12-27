using System.Net;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.Shell.Tests;

public sealed partial class ConsoleOperateObservabilityClientTests
{
    [Fact]
    public async Task OverviewReportsUnknownWhenMostStatusEndpointsFail()
    {
        var handler = new RecordingHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/api/v1/admin/version" => JsonResponse(
                new ConsoleApiEnvelope<AdminVersionResponse>
                {
                    Success = true,
                    Data = new AdminVersionResponse { Version = "2026.12.0+abcdef" }
                },
                OperateObservabilityJsonContext.Default.AdminVersionEnvelope),
            _ => new HttpResponseMessage(HttpStatusCode.InternalServerError)
        });

        var result = await CreateClient(handler).GetOverviewAsync();

        var environment = Assert.Single(result.Value!.Environments);
        Assert.Equal("unknown", environment.Health.NormalizedState);
        Assert.Contains("1 of 5 status endpoints responded", environment.Health.Description, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OverviewFlagsTelemetryDegradedWhenOtlpProbeFails()
    {
        var serverTime = DateTimeOffset.Parse("2026-12-26T10:00:00Z");
        var result = await CreateClient(BuildFailingProbeHandler(serverTime)).GetOverviewAsync();

        var environment = Assert.Single(result.Value!.Environments);
        Assert.Equal("degraded", environment.Health.NormalizedState);
        Assert.Contains("Connection refused to collector", environment.Health.Description, StringComparison.Ordinal);
        Assert.All(
            result.Value.TelemetryFacts.Where(f => f.Signal is "Trace export" or "Metrics export" or "Log export"),
            fact =>
            {
                Assert.Equal("degraded", fact.State.NormalizedState);
                Assert.Contains("Connection refused to collector", fact.State.Description, StringComparison.Ordinal);
            });
    }

    [Fact]
    public async Task EventQueryIncludesFailedSourceNamesInPartialMessage()
    {
        var handler = new RecordingHandler(_ => JsonResponse(
            new OperateEventPageResponse
            {
                Items = [],
                PartialResult = true,
                SourceErrors = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["audit"] = "timeout",
                    ["logs"] = "unavailable"
                }
            },
            OperateObservabilityJsonContext.Default.OperateEventPageResponse));

        var result = await CreateClient(handler).QueryEventsAsync(new OperateEventQuery());

        Assert.True(result.PartialResult);
        Assert.Contains("audit: timeout", result.Message, StringComparison.Ordinal);
        Assert.Contains("logs: unavailable", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task JobDetailFlagsTruncatedLogsWhenNextCursorIsPresent()
    {
        var handler = new RecordingHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/api/v1/admin/jobs/job-1" => JsonResponse(
                new ConsoleJobDetail { JobId = "job-1", Kind = "geoprocessing", Status = "Succeeded", WorkloadName = "buffer" },
                OperateObservabilityJsonContext.Default.ConsoleJobDetail),
            "/api/v1/admin/jobs/job-1/logs" => JsonResponse(
                new ConsoleJobLogPageResponse
                {
                    JobId = "job-1",
                    State = "available",
                    Items = [new ConsoleJobLogEntry { Timestamp = DateTimeOffset.Parse("2026-12-26T10:00:00Z"), Level = "info", Message = "line 1" }],
                    NextCursor = "cursor-101"
                },
                OperateObservabilityJsonContext.Default.ConsoleJobLogPageResponse),
            "/api/v1/admin/jobs/job-1/artifacts" => JsonResponse(
                new ConsoleJobArtifactPageResponse { JobId = "job-1", Items = [] },
                OperateObservabilityJsonContext.Default.ConsoleJobArtifactPageResponse),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound)
        });

        var result = await CreateClient(handler).GetJobDetailAsync("job-1");

        Assert.True(result.Value!.LogsTruncated);
        Assert.Equal("cursor-101", result.Value.LogsNextCursor);
    }

    private static RecordingHandler BuildFailingProbeHandler(DateTimeOffset serverTime) =>
        new(request => request.RequestUri!.AbsolutePath switch
        {
            "/api/v1/admin/version" => JsonResponse(
                new ConsoleApiEnvelope<AdminVersionResponse> { Success = true, Data = new() { Version = "2026.12.0", ServerTime = serverTime } },
                OperateObservabilityJsonContext.Default.AdminVersionEnvelope),
            "/api/v1/admin/capabilities" => JsonResponse(
                new ConsoleApiEnvelope<AdminCapabilitiesResponse> { Success = true, Data = new() { MetadataApiVersion = "v2", MetadataSchemaVersion = "s2" } },
                OperateObservabilityJsonContext.Default.AdminCapabilitiesEnvelope),
            "/api/v1/admin/observability/telemetry" => JsonResponse(
                new OperateTelemetryStatusResponse
                {
                    GeneratedAt = serverTime,
                    TracingEnabled = true,
                    MetricsEnabled = true,
                    LogsEnabled = true,
                    OtlpConfigured = true,
                    OtlpEndpointValid = true,
                    OtlpExporterState = "configured",
                    TraceExportState = "configured",
                    MetricsExportState = "configured",
                    LogExportState = "configured",
                    OtlpProbeState = "unreachable",
                    OtlpLastProbeError = "Connection refused to collector"
                },
                OperateObservabilityJsonContext.Default.OperateTelemetryStatusResponse),
            "/api/v1/admin/observability/migrations" => JsonResponse(
                new OperateMigrationStatusResponse { Status = "succeeded", IsReady = true, PlanAvailable = true, GeneratedAt = serverTime },
                OperateObservabilityJsonContext.Default.OperateMigrationStatusResponse),
            "/api/v1/admin/observability/errors" => JsonResponse(
                new OperateRecentErrorsResponse { Capacity = 32, InstanceId = "s1", Errors = [] },
                OperateObservabilityJsonContext.Default.OperateRecentErrorsResponse),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound)
        });
}
