using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.Shell.Tests;

public sealed class OperateAlertRulesValidationTests
{
    [Theory]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("-Infinity")]
    public async Task TestRuleAsync_RejectsNonFiniteThreshold(string threshold)
    {
        var source = new ServerOperateAlertRulesDataSource(new UnusedObservability(), new UnusedRules());
        var draft = new OperateAlertRuleDraft(
            ServiceId: "svc",
            LayerId: 1,
            Name: "High latency",
            TriggerType: "threshold",
            Condition: new OperateAlertRuleCondition("latency", ">", threshold),
            DeliveryChannels: []);

        var result = await source.TestRuleAsync(draft);

        Assert.False(result.IsValid);
        Assert.NotEmpty(result.Errors);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(int.MaxValue)]
    public async Task TestRuleAsync_RejectsOutOfRangeDwellMinutes(int minutes)
    {
        var source = new ServerOperateAlertRulesDataSource(new UnusedObservability(), new UnusedRules());
        var draft = new OperateAlertRuleDraft(
            ServiceId: "svc",
            LayerId: 1,
            Name: "Dwell",
            TriggerType: "dwell",
            Condition: new OperateAlertRuleCondition("speed", "<", "5", DwellMinutes: minutes),
            DeliveryChannels: []);

        var result = await source.TestRuleAsync(draft);

        Assert.False(result.IsValid);
        Assert.NotEmpty(result.Errors);
    }

    private sealed class UnusedObservability : IConsoleOperateObservabilityClient
    {
        public Task<OperateSectionResult<OperateFleetOverview>> GetOverviewAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<OperateSectionResult<IReadOnlyList<OperateEventRow>>> QueryEventsAsync(OperateEventQuery query, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<OperateSectionResult<OperateLogsView>> GetLogsAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<OperateSectionResult<IReadOnlyList<OperateAlertRecord>>> GetAlertsAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<OperateSectionResult<OperateRulesView>> GetRulesAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<OperateSectionResult<IReadOnlyList<OperateJobRun>>> GetJobsAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<OperateSectionResult<IReadOnlyList<OperateJobRun>>> GetJobsAsync(string? kind, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<OperateSectionResult<IReadOnlyList<OperateJobRun>>> GetGeoprocessingJobsAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<OperateSectionResult<OperateJobRun>> GetJobDetailAsync(string jobRunId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<OperateSectionResult<OperateJobControlOutcome>> CancelJobAsync(string jobRunId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<OperateSectionResult<OperateJobControlOutcome>> RetryJobAsync(string jobRunId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<OperateSectionResult<OperateJobStepsView>> GetJobStepsAsync(string jobRunId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<OperateSectionResult<IReadOnlyList<OperateInvestigation>>> GetInvestigationsAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<OperateSectionResult<IReadOnlyList<OperateRecentError>>> GetRecentErrorsAsync(int limit = 10, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class UnusedRules : IConsoleAlertRulesClient
    {
        public Task<OperateSectionResult<AlertRuleResponse>> GetRuleAsync(long ruleId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<OperateSectionResult<AlertRuleHealthResponse>> GetRuleHealthAsync(long ruleId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<OperateSectionResult<AlertRuleTestResponse>> TestRuleAsync(AlertRuleRequest rule, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<OperateSectionResult<AlertRuleResponse>> SaveRuleAsync(long? ruleId, AlertRuleRequest rule, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<OperateSectionResult<AlertRuleResponse>> SetRuleEnabledAsync(long ruleId, bool enabled, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
