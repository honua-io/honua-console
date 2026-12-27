using Honua.Console.Contracts;
using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

public sealed partial class HttpConsoleOperateObservabilityClient
{
    private static string BuildEventPartialMessage(OperateEventPageResponse page)
    {
        if (!page.PartialResult)
        {
            return string.Empty;
        }

        if (page.SourceErrors is not { Count: > 0 } errors)
        {
            return "One or more event sources returned a partial result.";
        }

        var detail = string.Join(
            "; ",
            errors.OrderBy(item => item.Key, StringComparer.Ordinal)
                .Select(item => $"{item.Key}: {item.Value}"));
        return $"One or more event sources failed ({detail}).";
    }

    private static OperateStatus ResolveReadCoverageHealth(int respondedCount, int totalEndpoints)
    {
        if (respondedCount == totalEndpoints)
        {
            return new OperateStatus("healthy", "Server overview endpoints responded with live admin data.");
        }

        var state = respondedCount * 2 < totalEndpoints ? "unknown" : "degraded";
        return new OperateStatus(
            state,
            $"Server overview is partial: {respondedCount.ToString(System.Globalization.CultureInfo.InvariantCulture)} of {totalEndpoints.ToString(System.Globalization.CultureInfo.InvariantCulture)} status endpoints responded.");
    }

    private static OperateStatus TelemetryContractStatus(OperateTelemetryStatusResponse telemetry)
    {
        if (HasTelemetryFailure(telemetry))
        {
            return new OperateStatus("degraded", TelemetryFailureMessage(telemetry));
        }

        if (!telemetry.TracingEnabled && !telemetry.MetricsEnabled && !telemetry.LogsEnabled)
        {
            return new OperateStatus("disabled", "Tracing, metrics, and log export are disabled.");
        }

        return new OperateStatus("healthy", "Telemetry export state returned by honua-server.");
    }

    private static string TelemetryFailureMessage(OperateTelemetryStatusResponse telemetry) =>
        FirstNonBlank(
            telemetry.LastExportError,
            telemetry.OtlpLastProbeError,
            telemetry.OtlpConfigured && !telemetry.OtlpEndpointValid
                ? "The configured OTLP endpoint is invalid."
                : "One or more telemetry exporters are failing or misconfigured.");

    private static bool HasTelemetryFailure(OperateTelemetryStatusResponse telemetry) =>
        (telemetry.OtlpConfigured && !telemetry.OtlpEndpointValid)
        || !string.IsNullOrWhiteSpace(telemetry.LastExportError)
        || !string.IsNullOrWhiteSpace(telemetry.OtlpLastProbeError)
        || IsTelemetryFailureState(NormalizeServerState(telemetry.OtlpExporterState))
        || IsTelemetryFailureState(NormalizeServerState(telemetry.OtlpProbeState))
        || IsTelemetryFailureState(NormalizeServerState(telemetry.TraceExportState))
        || IsTelemetryFailureState(NormalizeServerState(telemetry.MetricsExportState))
        || IsTelemetryFailureState(NormalizeServerState(telemetry.LogExportState));

    private static bool IsTelemetryFailureState(string state) =>
        state is "misconfigured" or "exporter misconfigured" or "failed" or "failing" or "unhealthy"
            or "unreachable" or "auth failure" or "authfailure";
}
