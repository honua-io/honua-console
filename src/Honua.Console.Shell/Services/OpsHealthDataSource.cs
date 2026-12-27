using System.Globalization;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

public interface IOpsHealthDataSource
{
    Task<OperateSectionResult<OpsHealthView>> GetSnapshotAsync(CancellationToken cancellationToken = default);

    Task<OperateSectionResult<OpsHealthTrendView>> GetHistoryAsync(
        OpsHealthTrendRangeSelection selection,
        CancellationToken cancellationToken = default);
}

// Each offered window and resolution pair matches a server rollup tier that has rows once the store has been running.
public sealed record OpsHealthTrendRangeSelection(string Label, string Window, string Resolution, bool PerReplica)
{
    public static readonly OpsHealthTrendRangeSelection LastHour = new("Last hour", "1h", "1m", false);
    public static readonly OpsHealthTrendRangeSelection Last24Hours = new("Last 24 hours", "24h", "5m", false);
    public static readonly OpsHealthTrendRangeSelection Last7Days = new("Last 7 days", "7d", "1h", false);

    public static IReadOnlyList<OpsHealthTrendRangeSelection> Options { get; } = [LastHour, Last24Hours, Last7Days];

    public OpsHealthTrendRangeSelection WithPerReplica(bool perReplica) => this with { PerReplica = perReplica };
}

public sealed class OpsHealthDataSource : IOpsHealthDataSource
{
    // Serving-latency SLO thresholds aligned with honua-server OpsFindingsOptions so a quiet server
    // with only a handful of requests is not flagged as an SLO breach.
    private const double P95BreachMs = 1000.0;
    private const long MinServingSamplesForSlo = 20;
    internal const double ErrorRateWarn = 0.01;
    internal const double ErrorRateCritical = 0.05;

    private readonly IConsoleOpsHealthClient _client;

    public OpsHealthDataSource(IConsoleOpsHealthClient client)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
    }

    public async Task<OperateSectionResult<OpsHealthView>> GetSnapshotAsync(
        CancellationToken cancellationToken = default)
    {
        var result = await _client.GetSnapshotAsync(cancellationToken).ConfigureAwait(false);
        if (!result.IsAllowed)
        {
            return OperateSectionResult<OpsHealthView>.Denied(result.Status, result.Message);
        }

        return OperateSectionResult<OpsHealthView>.Allowed(Map(result.Value!));
    }

    public async Task<OperateSectionResult<OpsHealthTrendView>> GetHistoryAsync(
        OpsHealthTrendRangeSelection selection,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(selection);

        var result = await _client
            .GetHistoryAsync(new ConsoleOpsHealthHistoryQuery(selection.Window, selection.Resolution, selection.PerReplica), cancellationToken)
            .ConfigureAwait(false);
        if (!result.IsAllowed)
        {
            return OperateSectionResult<OpsHealthTrendView>.Denied(result.Status, result.Message);
        }

        return OperateSectionResult<OpsHealthTrendView>.Allowed(OpsHealthTrendMapper.Map(result.Value!, selection.Label));
    }

    internal static OpsHealthView Map(OpsHealthSnapshotResponse snapshot)
    {
        return new OpsHealthView(
            ReportStatus(snapshot.OverallStatus),
            FormatTimestamp(snapshot.GeneratedAt),
            MapHealth(snapshot.Health),
            MapServingLatency(snapshot.ServingLatency),
            MapGeoprocessing(snapshot.Geoprocessing),
            MapAlertDispatch(snapshot.AlertDispatch),
            MapDeploy(snapshot.Deploy),
            MapDatabase(snapshot.Database),
            (snapshot.ManagedTargets ?? []).Select(target => new OpsManagedTargetView(
                string.IsNullOrWhiteSpace(target.TargetId) ? "(unknown)" : target.TargetId!,
                target.Available,
                target.Available ? (target.Services ?? []).Select(service => new OpsManagedServiceView(
                    string.IsNullOrWhiteSpace(service.Name) ? "(unknown)" : service.Name!,
                    string.IsNullOrWhiteSpace(service.Status) ? "unknown" : service.Status!,
                    ReportStatus(service.Status))).ToArray() : [])).ToArray());
    }

    private static OpsHealthChecksView MapHealth(OpsHealthChecksResponse? health)
    {
        if (health is null)
        {
            return new OpsHealthChecksView(Neutral("Health checks were not reported."), "unknown", []);
        }

        var entries = (health.Entries ?? [])
            .Select(entry => new OpsHealthCheckEntryView(
                string.IsNullOrWhiteSpace(entry.Name) ? "(unnamed)" : entry.Name!,
                ReportStatus(entry.Status),
                FormatMs(entry.DurationMs),
                string.IsNullOrWhiteSpace(entry.Description) ? string.Empty : entry.Description!))
            .ToArray();

        return new OpsHealthChecksView(ReportStatus(health.Status), FormatMs(health.TotalDurationMs), entries);
    }

    private static OpsServingLatencyView MapServingLatency(OpsServingLatencyResponse? latency)
    {
        if (latency is null)
        {
            return new OpsServingLatencyView("unknown", []);
        }

        var rows = (latency.Protocols ?? [])
            .Select(p => new OpsServingLatencyRowView(
                string.IsNullOrWhiteSpace(p.Protocol) ? "(unknown)" : p.Protocol!,
                p.RequestCount,
                p.ErrorCount,
                p.ErrorRate is { } errorRate ? Percent(errorRate) : null,
                FormatMs(p.P50Ms),
                FormatMs(p.P95Ms),
                FormatMs(p.P99Ms),
                FormatMs(p.MaxMs),
                LatencyRowStatus(p.RequestCount, p.P95Ms, p.ErrorRate)))
            .ToArray();

        var windowLabel = FormatWindowLabel(latency.WindowSeconds);

        return new OpsServingLatencyView(windowLabel, rows);
    }

    private static string FormatWindowLabel(double windowSeconds)
    {
        if (windowSeconds <= 0)
        {
            return "Rolling window";
        }

        if (windowSeconds >= 60 && Math.Abs(windowSeconds % 60) < 0.001)
        {
            var minutes = (long)Math.Round(windowSeconds / 60);
            return minutes == 1 ? "Last 1 min" : $"Last {minutes} min";
        }

        return $"Last {windowSeconds.ToString("0", CultureInfo.InvariantCulture)}s";
    }

    private static OperateStatus LatencyRowStatus(long requestCount, double p95Ms, double? measuredErrorRate)
    {
        if (requestCount < MinServingSamplesForSlo)
        {
            return Neutral($"Not enough requests yet ({requestCount.ToString(CultureInfo.InvariantCulture)} sampled; SLO checks require at least {MinServingSamplesForSlo.ToString(CultureInfo.InvariantCulture)}).");
        }

        if (measuredErrorRate is not { } errorRate)
        {
            return p95Ms >= P95BreachMs
                ? Warning($"p95 {FormatMs(p95Ms)} breaches an SLO threshold. The error rate was not measured.")
                : Success($"p95 {FormatMs(p95Ms)}. The error rate was not measured.");
        }

        if (errorRate >= ErrorRateCritical)
        {
            return Danger($"Error rate {Percent(errorRate)} exceeds the critical threshold.");
        }

        if (errorRate >= ErrorRateWarn || p95Ms >= P95BreachMs)
        {
            return Warning($"p95 {FormatMs(p95Ms)} / error rate {Percent(errorRate)} breaches an SLO threshold.");
        }

        return Success($"p95 {FormatMs(p95Ms)}, error rate {Percent(errorRate)}.");
    }

    private static OpsGpQueueView MapGeoprocessing(OpsGpQueueResponse? gp)
    {
        if (gp is null || !gp.Available)
        {
            return new OpsGpQueueView(
                gp?.TotalActive ?? 0,
                false,
                Neutral("Geoprocessing queue telemetry isn't available on the connected server yet."),
                []);
        }

        var buckets = (gp.Buckets ?? [])
            .Select(b => new OpsGpQueueBucketView(
                string.IsNullOrWhiteSpace(b.Status) ? "(unknown)" : b.Status!,
                string.IsNullOrWhiteSpace(b.Backend) ? "(unknown)" : b.Backend!,
                b.Count))
            .ToArray();

        var status = gp.TotalActive == 0
            ? Success("No active geoprocessing jobs.")
            : Info(gp.TotalActive == 1 ? "1 active geoprocessing job." : $"{gp.TotalActive} active geoprocessing jobs.");

        return new OpsGpQueueView(gp.TotalActive, true, status, buckets);
    }

    private static OpsAlertDispatchView MapAlertDispatch(OpsAlertDispatchResponse? dispatch)
    {
        if (dispatch is null)
        {
            return new OpsAlertDispatchView(
                Neutral("Alert-dispatch telemetry was not reported."),
                false, false, false, "—", "—", "—", false);
        }

        var deadLettered = dispatch.DeadLetteredCount ?? 0;
        var pending = dispatch.PendingCount ?? 0;
        var hasDeadLetters = deadLettered > 0;

        OperateStatus status;
        if (!dispatch.DispatcherEnabled)
        {
            status = Neutral("The alert pipeline is disabled by configuration.");
        }
        else if (dispatch.StoragePollFailing || !dispatch.DispatcherRunning)
        {
            status = Danger("The alert dispatcher is not polling the backlog store.");
        }
        else if (hasDeadLetters)
        {
            status = Warning(deadLettered == 1 ? "1 alert dead-lettered." : $"{deadLettered} alerts dead-lettered.");
        }
        else if (pending > 0)
        {
            status = Info(pending == 1 ? "1 alert pending dispatch." : $"{pending} alerts pending dispatch.");
        }
        else
        {
            status = Success("Alert dispatch is healthy with no backlog.");
        }

        return new OpsAlertDispatchView(
            status,
            dispatch.DispatcherRunning,
            dispatch.DispatcherEnabled,
            dispatch.StoragePollFailing,
            dispatch.LastPollAt is { } at ? FormatTimestamp(at) : "Never",
            dispatch.PendingCount is { } p ? p.ToString(CultureInfo.InvariantCulture) : "—",
            dispatch.DeadLetteredCount is { } d ? d.ToString(CultureInfo.InvariantCulture) : "—",
            hasDeadLetters);
    }

    private static OpsDeployReadinessView MapDeploy(OpsDeployReadinessResponse? deploy)
    {
        if (deploy is null)
        {
            return new OpsDeployReadinessView(
                Neutral("Deploy readiness was not reported."),
                false, 0, 0,
                new OpsPlatformReleaseView("not declared", false, false, Neutral("No platform release is declared."), []));
        }

        var status = deploy.ReadyForCoordinatedDeploy
            ? Success("Ready for a coordinated deploy.")
            : Warning(BlockedDeployReason(deploy));

        var release = deploy.PlatformRelease;
        var skewed = release?.SkewedIds ?? [];
        OperateStatus coVersionStatus;
        if (release is null || !release.ReleaseDeclared)
        {
            coVersionStatus = Neutral("No platform release is declared.");
        }
        else if (release.IsCoVersioned)
        {
            coVersionStatus = Success("All components match the declared release.");
        }
        else
        {
            coVersionStatus = Warning(skewed.Count == 1
                ? "1 component does not match the declared release."
                : $"{skewed.Count} components do not match the declared release.");
        }

        var platformRelease = new OpsPlatformReleaseView(
            string.IsNullOrWhiteSpace(release?.ReleaseVersion) ? "not declared" : release!.ReleaseVersion!,
            release?.ReleaseDeclared ?? false,
            release?.IsCoVersioned ?? false,
            coVersionStatus,
            skewed);

        return new OpsDeployReadinessView(
            status,
            deploy.ReadyForCoordinatedDeploy,
            deploy.PendingMigrationsCount,
            deploy.PendingContractScriptsCount,
            platformRelease);
    }

    private static OpsDatabaseView MapDatabase(OpsDatabaseResponse? database)
    {
        if (database is null)
        {
            return new OpsDatabaseView(
                NoDataBar(),
                NoDataBar(),
                NoDataBar(),
                0, 0, 0);
        }

        var poolBar = database.HasConnectionPoolData && database.ConnectionPoolUtilization is { } util
            ? Bar(util * 100.0, Percent(util), SaturationStatus(util), hasData: true)
            : NoDataBar();

        var cacheBar = CacheBar(database);

        return new OpsDatabaseView(
            poolBar,
            cacheBar,
            ErrorRateBar(database.ErrorRate),
            database.ActiveConnections,
            database.ConnectionAcquisitionTimeouts,
            database.ConnectionAcquisitionFailures);
    }


    private static string BlockedDeployReason(OpsDeployReadinessResponse deploy) =>
        deploy.PendingContractScriptsCount > 0
            ? "A coordinated deploy is blocked by pending contract scripts."
            : deploy.PendingMigrationsCount > 0
                ? "A coordinated deploy is blocked by pending migrations."
                : "A coordinated deploy is blocked.";

    private static OperateStatus ReportStatus(string? status) =>
        (status?.Trim().ToLowerInvariant()) switch
        {
            "healthy" => Success("Healthy."),
            "degraded" => Warning("Degraded."),
            "unhealthy" or "critical" => Danger("Unhealthy."),
            "ready" => Success("Ready."),
            "blocked" => Warning("Blocked."),
            null or "" => Neutral("Status not reported."),
            _ => Neutral(status!)
        };

    private static OperateStatus SaturationStatus(double ratio) => ratio switch
    {
        >= 0.9 => Danger($"Saturation is very high ({Percent(ratio)})."),
        >= 0.8 => Warning($"Saturation is high ({Percent(ratio)})."),
        _ => Success($"Saturation is healthy ({Percent(ratio)}).")
    };

    // A hit ratio over an idle server's first lookups says nothing about the cache; the server's default floor is 200 lookups.
    internal const long MinCacheLookupsForRatio = 200;

    private static OperateMetricBar CacheBar(OpsDatabaseResponse database)
    {
        if (database.CacheLookups is { } lookups && lookups < MinCacheLookupsForRatio)
            return new(0, "Not enough traffic yet", Neutral("The cache has not served enough requests to judge its hit ratio."), HasData: false);
        var ratio = database.CacheHitRatio;
        var status = ratio >= 0.8
            ? Success($"Cache hit ratio is healthy ({Percent(ratio)}).")
            : Warning($"Cache hit ratio is below the healthy threshold ({Percent(ratio)}).");
        return Bar(ratio * 100.0, Percent(ratio), status, hasData: true);
    }

    private static OperateMetricBar ErrorRateBar(double? measuredErrorRate)
    {
        if (measuredErrorRate is not { } errorRate)
            return Bar(0, "Not enough data", Neutral("The server error rate was not measured."), hasData: false);
        var status = errorRate >= ErrorRateCritical
            ? Danger($"Server error rate is very high ({Percent(errorRate)}).")
            : errorRate >= ErrorRateWarn
                ? Warning($"Server error rate is elevated ({Percent(errorRate)}).")
                : Success($"Server error rate is healthy ({Percent(errorRate)}).");
        return Bar(errorRate * 100.0, Percent(errorRate), status, hasData: true);
    }

    private static OperateMetricBar NoDataBar() =>
        new(0, "—", Neutral("Telemetry is unavailable for the active provider."), HasData: false);

    private static OperateMetricBar Bar(double percent, string displayValue, OperateStatus status, bool hasData) =>
        new(percent, displayValue, status, hasData);

    private static OperateStatus Success(string description) => new("healthy", description);

    private static OperateStatus Info(string description) => new("info", description);

    private static OperateStatus Warning(string description) => new("warning", description);

    private static OperateStatus Danger(string description) => new("critical", description);

    private static OperateStatus Neutral(string description) => new("unknown", description);

    private static string Percent(double ratio) =>
        (ratio * 100.0).ToString("0.0", CultureInfo.InvariantCulture) + "%";

    private static string FormatMs(double milliseconds) =>
        milliseconds.ToString("0.0", CultureInfo.InvariantCulture) + " ms";

    private static string FormatTimestamp(DateTimeOffset timestamp) =>
        timestamp == default
            ? "unknown"
            : ConsoleTimestampFormatter.FormatDateTimeWithSeconds(timestamp);
}
