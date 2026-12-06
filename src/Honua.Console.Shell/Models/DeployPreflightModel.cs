using Honua.Console.Contracts;

namespace Honua.Console.Shell.Models;

public sealed record DeployPreflightView(
    OperateStatus Status,
    bool ReadyForCoordinatedDeploy,
    string Message,
    bool DiagnosticsIncluded,
    bool UpgradeRequired,
    bool PlanAvailable,
    IReadOnlyList<string> PendingScripts,
    IReadOnlyList<string> ExecutedButNotDiscoveredScripts,
    string? PlanError,
    bool DatabaseCompatible,
    IReadOnlyList<string> DatabaseWarnings,
    string? DatabaseErrorMessage,
    bool PlatformReleaseDeclared,
    bool PlatformReleaseCoVersioned,
    IReadOnlyList<string> SkewedPlaneIds,
    IReadOnlyList<ServingRevisionView>? ObservedServing = null)
{
    public IReadOnlyList<ServingRevisionView> Serving => ObservedServing ?? [];
    public string? ContractApprovalNonce { get; init; }
    public DeployPreflightBackupHookResponse? BackupHook { get; init; }
    public bool BlocksSubmit => !ReadyForCoordinatedDeploy;

    public IReadOnlyList<string> BlockingReasons
    {
        get
        {
            if (!BlocksSubmit)
            {
                return [];
            }

            var reasons = new List<string>();
            if (PendingScripts.Count > 0)
            {
                reasons.Add($"{PendingScripts.Count} pending contract migration script(s) must run before this environment can coordinate a deploy.");
            }

            if (!DatabaseCompatible)
            {
                reasons.Add(string.IsNullOrWhiteSpace(DatabaseErrorMessage)
                    ? "The database does not meet Honua's compatibility requirements."
                    : DatabaseErrorMessage);
            }

            if (PlatformReleaseDeclared && !PlatformReleaseCoVersioned)
            {
                reasons.Add(SkewedPlaneIds.Count > 0
                    ? $"The declared platform release is skewed on {SkewedPlaneIds.Count} plane(s): {string.Join(", ", SkewedPlaneIds)}."
                    : "The declared platform release is not co-versioned across planes.");
            }

            if (reasons.Count == 0)
            {
                reasons.Add(string.IsNullOrWhiteSpace(Message)
                    ? "The connected server reports this environment is not ready for a coordinated deploy."
                    : Message);
            }

            return reasons;
        }
    }
}

public static class DeployBackupHookPresentation
{
    public static string Describe(DeployPreflightBackupHookResponse hook) => hook switch
    {
        { Configured: false } => "No pre-migration backup command is configured on the server, so pending contract migrations run without a backup.",
        { RequiredForPendingSet: false } => "A backup command is configured, but the server does not require it for the pending contract migrations.",
        { RanForPendingSet: false } => "A backup runs before the pending contract migrations.",
        { Succeeded: true } => "The backup for the pending contract migrations succeeded.",
        _ => $"The backup for the pending contract migrations failed ({hook.Outcome ?? "no reason reported"}). The migrations do not run until a backup succeeds.",
    };
}

public sealed record ServingRevisionView(
    string Id,
    string ObservationStatus,
    string? ObservedArtifactReference,
    string? ObservedImageId,
    string? ServerVersion,
    DateTimeOffset? ObservedAt);

public static class DeployPreflightMapper
{
    public static DeployPreflightView Map(DeployPreflightResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);

        var migration = response.Migration;
        var db = response.DatabaseCompatibility;
        var platformRelease = response.PlatformRelease;

        return new DeployPreflightView(
            Status: StatusFor(response.Status, response.ReadyForCoordinatedDeploy),
            ReadyForCoordinatedDeploy: response.ReadyForCoordinatedDeploy,
            Message: response.Message,
            DiagnosticsIncluded: migration is not null || db is not null || platformRelease is not null,
            UpgradeRequired: migration?.UpgradeRequired ?? false,
            PlanAvailable: migration?.PlanAvailable ?? false,
            PendingScripts: migration?.PendingScripts ?? [],
            ExecutedButNotDiscoveredScripts: migration?.ExecutedButNotDiscoveredScripts ?? [],
            PlanError: migration?.PlanError,
            DatabaseCompatible: db?.IsCompatible ?? true,
            DatabaseWarnings: db?.Warnings ?? [],
            DatabaseErrorMessage: db?.ErrorMessage,
            PlatformReleaseDeclared: platformRelease?.ReleaseDeclared ?? false,
            PlatformReleaseCoVersioned: platformRelease?.IsCoVersioned ?? true,
            SkewedPlaneIds: platformRelease?.SkewedIds ?? [],
            ObservedServing: platformRelease?.Serving.Select(plane =>
            {
                var observed = string.Equals(plane.ObservationStatus, "observed", StringComparison.OrdinalIgnoreCase);
                return new ServingRevisionView(
                    plane.Id,
                    plane.ObservationStatus ?? "notObserved",
                    observed ? plane.ObservedArtifactReference : null,
                    observed ? plane.ObservedImageId : null,
                    observed ? plane.ServerVersion : null,
                    observed ? plane.ObservedAt : null);
            }).ToArray() ?? [])
        {
            ContractApprovalNonce = string.IsNullOrWhiteSpace(migration?.ContractApprovalNonce) ? null : migration.ContractApprovalNonce.Trim(),
            BackupHook = migration?.BackupHook
        };
    }

    private static OperateStatus StatusFor(string rawStatus, bool ready) =>
        ready
            ? new OperateStatus("healthy", string.IsNullOrWhiteSpace(rawStatus) ? "Ready for a coordinated deploy." : rawStatus)
            : new OperateStatus("warning", string.IsNullOrWhiteSpace(rawStatus) ? "Not ready for a coordinated deploy." : rawStatus);
}
