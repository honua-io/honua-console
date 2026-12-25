using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.Shell.Tests;

public sealed class OperateUpgradeErrorRateTests
{
    [Theory]
    [InlineData(0, 0, "unknown: Not known after the upgrade.")]
    [InlineData(19, 0, "unknown: Not known after the upgrade.")]
    [InlineData(20, 0, "healthy: There was a problem when the operation was opened, and none after it succeeded.")]
    [InlineData(20, 10, "critical: There was a problem when the operation was opened, and also after it succeeded.")]
    public void ErrorRate_IsComparedFromTheRequestsThatWereCounted(long requests, long errors, string expected)
    {
        var row = Assert.Single(Summary(Reading(40, 20), Reading(requests, errors)).Rows, row => row.Label == "Server error rate");

        Assert.Equal(expected, $"{row.Verdict.Label}: {row.Verdict.Description}");
    }

    [Theory]
    [InlineData(40, 0)]
    [InlineData(13, 12)]
    public void ErrorRate_IsJudgedFromTheCountsWhenTheServerSendsNoRate(long tiles, long features)
    {
        var reading = new OpsHealthSnapshotResponse
        {
            OverallStatus = "Healthy",
            ServingLatency = new() { Protocols = [WithoutRate("tiles", tiles), WithoutRate("features", features)] },
            Database = new() { ErrorRate = null },
        };

        var row = Assert.Single(Summary(reading, reading).Rows, row => row.Label == "Server error rate");

        Assert.Equal("healthy", row.Verdict.Label);
    }

    private static OpsServingLatencyProtocolResponse WithoutRate(string name, long requests) =>
        new() { Protocol = name, RequestCount = requests };

    [Fact]
    public void BreachesAreNotComparedWhenTheErrorRateWasNotMeasured()
    {
        var row = Assert.Single(Summary(Reading(40, 20), Reading(1, 0)).Rows, row => row.Label == "SLO breaches");

        Assert.Equal(
            "Not compared. 7 signals are counted. Not known when opened: 4. Not known after it succeeded: 6.",
            row.Verdict.Description);
        Assert.Equal("unknown", row.Verdict.Label);
    }

    private static OperateUpgradeVerifySummaryData Summary(OpsHealthSnapshotResponse before, OpsHealthSnapshotResponse after) =>
        OperateUpgradeVerifySummaryData.Build(
            OperateSectionResult<OpsHealthView>.Allowed(OpsHealthDataSource.Map(before)),
            OperateSectionResult<OpsHealthView>.Allowed(OpsHealthDataSource.Map(after)));

    // The rate that the server reports beside the counts is 0 here, as it is for an instance that has just started.
    private static OpsHealthSnapshotResponse Reading(long requests, long errors) => new()
    {
        OverallStatus = "Healthy",
        ServingLatency = new() { Protocols = requests == 0 ? [] : [Protocol("tiles", requests - 1, errors), Protocol("features", 1, 0)] },
        Database = new() { ErrorRate = 0 },
    };

    private static OpsServingLatencyProtocolResponse Protocol(string name, long requests, long errors) =>
        new()
        {
            Protocol = name,
            RequestCount = requests,
            ErrorCount = errors,
            ErrorRate = requests == 0 ? null : (double)errors / requests,
        };
}
