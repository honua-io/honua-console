using Honua.Console.Shell.Services;

namespace Honua.Console.Shell.Models;

public sealed record OperateUpgradeVerifyRow(string Label, string Before, string After, OperateStatus Verdict);

// "Before" is the reading taken when the operation was opened, which is only useful while the operation had not finished.
public sealed record OperateUpgradeVerifySummaryData(IReadOnlyList<OperateUpgradeVerifyRow> Rows, bool BeforeAvailable, bool AfterAvailable)
{
    private const string NotReported = "unknown";

    // The server's default minimum. A smaller number of requests says nothing about the error rate.
    private const long DefaultMinRequestsForErrorRate = 20;

    public static OperateUpgradeVerifySummaryData Build(
        OperateSectionResult<OpsHealthView>? before,
        OperateSectionResult<OpsHealthView>? after)
    {
        var beforeView = before is { IsAllowed: true } ? before.Value : null;
        var afterView = after is { IsAllowed: true } ? after.Value : null;

        var rows = new List<OperateUpgradeVerifyRow>
        {
            Row("Overall status", beforeView?.Overall, afterView?.Overall),
            Row("Health checks", beforeView?.Health.Status, afterView?.Health.Status),
            Row("Alert dispatch", beforeView?.AlertDispatch.Status, afterView?.AlertDispatch.Status),
            Row("Server error rate", ErrorRate(beforeView), ErrorRate(afterView)),
        };

        if (beforeView is not null && afterView is not null)
        {
            rows.Add(BreachRow(beforeView, afterView));
        }

        return new OperateUpgradeVerifySummaryData(rows, beforeView is not null, afterView is not null);
    }

    private static OperateUpgradeVerifyRow Row(string label, OperateStatus? before, OperateStatus? after) => new(
        label,
        before?.Label ?? NotReported,
        after?.Label ?? NotReported,
        Verdict(before, after));

    // The verdict is about the state after the upgrade; the reading from before only explains it.
    private static OperateStatus Verdict(OperateStatus? before, OperateStatus? after)
    {
        if (!IsKnown(after))
        {
            return new OperateStatus(NotReported, "Not known after the upgrade.");
        }

        if (after!.IsBreach)
        {
            return new OperateStatus(after.IsFailure ? "critical" : "warning", DescribeProblem(before));
        }

        return IsKnown(before)
            ? new OperateStatus("healthy", before!.IsBreach ? "There was a problem when the operation was opened, and none after it succeeded." : "No problem reported when the operation was opened or after it succeeded.")
            : new OperateStatus(NotReported, "No problem reported after it succeeded. It was not known when the operation was opened.");
    }

    private static string DescribeProblem(OperateStatus? before) => IsKnown(before)
        ? before!.IsBreach ? "There was a problem when the operation was opened, and also after it succeeded." : "There was no problem when the operation was opened, but there was one after it succeeded."
        : "There was a problem after it succeeded. It was not known when the operation was opened.";

    // The rate that the server reports covers one of its instances only, and the counts of the protocols cover all of them.
    private static OperateStatus? ErrorRate(OpsHealthView? view)
    {
        if (view is null)
        {
            return null;
        }

        var requests = view.ServingLatency.Rows.Sum(row => row.RequestCount);
        var rate = (double)view.ServingLatency.Rows.Sum(row => row.ErrorCount) / Math.Max(requests, 1);
        var label = rate switch
        {
            _ when requests < DefaultMinRequestsForErrorRate => NotReported,
            >= OpsHealthDataSource.ErrorRateCritical => "critical",
            >= OpsHealthDataSource.ErrorRateWarn => "warning",
            _ => "healthy",
        };
        return new OperateStatus(label, string.Empty);
    }

    private static bool IsKnown(OperateStatus? status) => status is { IsNeutral: false };

    private static OperateUpgradeVerifyRow BreachRow(OpsHealthView before, OpsHealthView after)
    {
        var signals = CountedSignals(before).Concat(CountedSignals(after)).Select(signal => signal.Name).Distinct().ToArray();
        var unknownBefore = signals.Length - KnownSignals(before).Count();
        var unknownAfter = signals.Length - KnownSignals(after).Count();
        var breachesBefore = CountedSignals(before).Count(signal => signal.Status.IsBreach);
        var breachesAfter = CountedSignals(after).Count(signal => signal.Status.IsBreach);
        return new OperateUpgradeVerifyRow(
            "SLO breaches",
            BreachCountText(breachesBefore, unknownBefore),
            BreachCountText(breachesAfter, unknownAfter),
            unknownBefore + unknownAfter == 0
                ? BreachCountVerdict(breachesBefore, breachesAfter)
                : new OperateStatus(
                    breachesAfter == 0 ? NotReported : "warning",
                    $"Not compared. {signals.Length} signals are counted. Not known when opened: {unknownBefore}. Not known after it succeeded: {unknownAfter}."));
    }

    private static string BreachCountText(int breaches, int unknown) => unknown == 0 ? $"{breaches}" : $"{breaches}, {unknown} not known";

    // A protocol without a row in one of the readings is not known there.
    private static IEnumerable<(string Name, OperateStatus Status)> CountedSignals(OpsHealthView view) =>
    [
        .. view.ServingLatency.Rows.Select(row => ($"protocol {row.Protocol}", ProtocolStatus(row))),
        ("geoprocessing", view.Geoprocessing.Status),
        ("alerts", view.AlertDispatch.Status),
        ("deploy", view.Deploy.Status),
        ("connection pool", view.Database.PoolUtilization.Status),
        ("error rate", ErrorRate(view)!),
    ];

    private static IEnumerable<string> KnownSignals(OpsHealthView view) =>
        CountedSignals(view).GroupBy(signal => signal.Name).Where(group => group.All(signal => IsKnown(signal.Status))).Select(group => group.Key);

    // A protocol without a measured error rate is judged by its latency alone, so only a breach is certain.
    private static OperateStatus ProtocolStatus(OpsServingLatencyRowView row) =>
        row.ErrorRateLabel is null && !row.Status.IsBreach ? new OperateStatus(NotReported, row.Status.Description) : row.Status;

    private static OperateStatus BreachCountVerdict(int before, int after) => (before, after) switch
    {
        (_, 0) => new OperateStatus("healthy", before == 0 ? "None when the operation was opened or after it succeeded." : $"Fell from {before} to 0."),
        _ when after > before => new OperateStatus("warning", $"Rose from {before} to {after}."),
        _ when after < before => new OperateStatus("warning", $"Fell from {before} to {after}, not to 0."),
        _ => new OperateStatus("warning", $"{after} in both readings."),
    };
}
