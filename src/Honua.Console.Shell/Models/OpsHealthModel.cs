namespace Honua.Console.Shell.Models;

public sealed record OpsHealthView(
    OperateStatus Overall,
    string GeneratedAt,
    OpsHealthChecksView Health,
    OpsServingLatencyView ServingLatency,
    OpsGpQueueView Geoprocessing,
    OpsAlertDispatchView AlertDispatch,
    OpsDeployReadinessView Deploy,
    OpsDatabaseView Database,
    IReadOnlyList<OpsManagedTargetView>? ManagedTargetObservations = null)
{
    public const string BreachSummaryHref = "/operate/health#health-breaches";

    public IReadOnlyList<OpsManagedTargetView> ManagedTargets => ManagedTargetObservations ?? [];

    public int BreachCount => Breaches.Count;

    public bool HasUnmeasuredErrorRate => !Database.ErrorRate.HasData || ServingLatency.Rows.Any(row => row.ErrorRateLabel is null);

    public IReadOnlyList<string> Breaches =>
    [
        .. ServingLatency.Rows.Where(row => row.Status.IsBreach).Select(row => $"{row.Protocol} latency or error rate"),
        .. Geoprocessing.Status.IsBreach ? ["Geoprocessing queue"] : Array.Empty<string>(),
        .. AlertDispatch.Status.IsBreach ? ["Alert delivery"] : Array.Empty<string>(),
        .. Deploy.Status.IsBreach ? ["Deploy readiness"] : Array.Empty<string>(),
        .. Database.PoolUtilization.Status.IsBreach ? ["Database connection pool"] : Array.Empty<string>(),
        .. Database.ErrorRate.Status.IsBreach ? ["Server error rate"] : Array.Empty<string>(),
    ];
}

public sealed record OpsHealthChecksView(
    OperateStatus Status,
    string DurationLabel,
    IReadOnlyList<OpsHealthCheckEntryView> Entries);

public sealed record OpsHealthCheckEntryView(
    string Name,
    OperateStatus Status,
    string DurationLabel,
    string Description);

public sealed record OpsServingLatencyView(
    string WindowLabel,
    IReadOnlyList<OpsServingLatencyRowView> Rows)
{
    public bool HasBreach => Rows.Any(row => row.Status.IsFailure || row.Status.NormalizedState == "warning");
}

// A null ErrorRateLabel means the rate was not measured.
public sealed record OpsServingLatencyRowView(
    string Protocol,
    long RequestCount,
    long ErrorCount,
    string? ErrorRateLabel,
    string P50Label,
    string P95Label,
    string P99Label,
    string MaxLabel,
    OperateStatus Status);

public sealed record OpsGpQueueView(
    int TotalActive,
    bool Available,
    OperateStatus Status,
    IReadOnlyList<OpsGpQueueBucketView> Buckets);

public sealed record OpsGpQueueBucketView(
    string Status,
    string Backend,
    int Count);

public sealed record OpsAlertDispatchView(
    OperateStatus Status,
    bool DispatcherRunning,
    bool DispatcherEnabled,
    bool StoragePollFailing,
    string LastPollLabel,
    string PendingLabel,
    string DeadLetteredLabel,
    bool HasDeadLetters);

public sealed record OpsDeployReadinessView(
    OperateStatus Status,
    bool ReadyForCoordinatedDeploy,
    int PendingMigrationsCount,
    int PendingContractScriptsCount,
    OpsPlatformReleaseView PlatformRelease);

public sealed record OpsPlatformReleaseView(
    string ReleaseLabel,
    bool ReleaseDeclared,
    bool IsCoVersioned,
    OperateStatus CoVersionStatus,
    IReadOnlyList<string> SkewedIds);

public sealed record OpsDatabaseView(
    OperateMetricBar PoolUtilization,
    OperateMetricBar CacheHitRatio,
    OperateMetricBar ErrorRate,
    int ActiveConnections,
    long ConnectionAcquisitionTimeouts,
    long ConnectionAcquisitionFailures);

public sealed record OpsManagedTargetView(string TargetId, bool Available, IReadOnlyList<OpsManagedServiceView> Services);

public sealed record OpsManagedServiceView(string Name, string ObservedStatus, OperateStatus Status);
