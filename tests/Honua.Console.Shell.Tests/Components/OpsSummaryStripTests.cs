using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Components.Operate;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Tests.Components;

public sealed class OpsSummaryStripTests : ConsoleComponentTestBase
{
    [Fact]
    public async Task ReplayReset_WaitsForOlderReadThenReconcilesFreshInbox()
    {
        var inbox = new StubInboxClient
        {
            Result = OperateSectionResult<ApprovalInboxSnapshot>.Allowed(ApprovalInboxSnapshot.Empty)
        };
        var realtime = new StubRealtimeClient();
        Services.AddSingleton<IConsoleApprovalInboxClient>(inbox);
        Services.AddSingleton<IConsoleProposalRealtimeClient>(realtime);
        var cut = Render<OpsSummaryStrip>();
        var older = new TaskCompletionSource<OperateSectionResult<ApprovalInboxSnapshot>>(TaskCreationOptions.RunContinuationsAsynchronously);
        inbox.Read = _ => older.Task;
        var live = cut.InvokeAsync(() => realtime.RaiseProposalChanged(new ConsoleProposalEvent(
            ConsoleProposalEventKind.Pending, "p-9", ConsoleProposalKind.MetadataRelease,
            ConsoleProposalStatus.AwaitingApproval, "tester", ConsoleProposalRisk.Low, DateTimeOffset.UtcNow)));
        cut.WaitForAssertion(() => Assert.Equal(2, inbox.Reads));
        inbox.Read = null;
        inbox.Result = OperateSectionResult<ApprovalInboxSnapshot>.Allowed(new ApprovalInboxSnapshot(
            [new ApprovalInboxItem(ApprovalTicketType.PublishData, Proposal("p-9", ConsoleProposalStatus.AwaitingApproval))]));
        var reset = cut.InvokeAsync(realtime.RaiseResetAsync);
        Assert.False(reset.IsCompleted);
        Assert.Equal(2, inbox.Reads);
        older.SetResult(OperateSectionResult<ApprovalInboxSnapshot>.Allowed(ApprovalInboxSnapshot.Empty));
        await Task.WhenAll(live, reset).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(3, inbox.Reads);
        Assert.Equal("1", cut.Find("[data-summary-value='approvals']").TextContent.Trim());
    }

    [Fact]
    public async Task ReplayReset_FailedReadRejectsAcknowledgement_AndDisposeUnsubscribes()
    {
        var inbox = new StubInboxClient
        {
            Result = OperateSectionResult<ApprovalInboxSnapshot>.Allowed(ApprovalInboxSnapshot.Empty)
        };
        var realtime = new StubRealtimeClient();
        Services.AddSingleton<IConsoleApprovalInboxClient>(inbox);
        Services.AddSingleton<IConsoleProposalRealtimeClient>(realtime);
        var cut = Render<OpsSummaryStrip>();
        inbox.Result = OperateSectionResult<ApprovalInboxSnapshot>.Denied(OperateSectionStatus.Unavailable, "Unavailable");
        await Assert.ThrowsAsync<InvalidOperationException>(() => cut.InvokeAsync(realtime.RaiseResetAsync));
        await cut.InvokeAsync(() => cut.Instance.DisposeAsync().AsTask());
        var reads = inbox.Reads;
        await realtime.RaiseResetAsync();
        Assert.Equal(reads, inbox.Reads);
    }

    [Fact]
    public void SnapshotFreshness_UsesServerGenerationTime_AndDoesNotLetOtherReadsRefreshIt()
    {
        const string generatedAt = "2020-01-01 01:02 UTC";
        var health = new StubHealthDataSource
        {
            Result = OperateSectionResult<OpsHealthView>.Allowed(HealthyView() with { GeneratedAt = generatedAt })
        };
        Services.AddSingleton<IOpsHealthDataSource>(health);
        Services.AddSingleton<IConsoleApprovalInboxClient>(new StubInboxClient
        {
            Result = OperateSectionResult<ApprovalInboxSnapshot>.Allowed(ApprovalInboxSnapshot.Empty)
        });
        var strip = Render<OpsSummaryStrip>(parameters => parameters.Add(component => component.PollInterval,
            TimeSpan.FromMilliseconds(25)));
        Assert.Contains($"Updated {generatedAt}", strip.Find("[data-summary-liveness]").TextContent);
        Assert.Contains($"Last health snapshot {generatedAt}", strip.Find("[data-summary-liveness]").GetAttribute("title"));

        health.Result = OperateSectionResult<OpsHealthView>.Denied(OperateSectionStatus.Unavailable, "Unavailable");
        strip.WaitForAssertion(() =>
        {
            Assert.NotNull(strip.Find("[data-summary-error]"));
            Assert.Equal("Unavailable", strip.Find("[data-summary-unavailable='health']").TextContent.Trim());
            Assert.Contains($"Updated {generatedAt}", strip.Find("[data-summary-liveness]").TextContent);
            Assert.Contains($"Last health snapshot {generatedAt}", strip.Find("[data-summary-liveness]").GetAttribute("title"));
            Assert.DoesNotContain("health/findings as of", strip.Markup);
        });
    }

    [Fact]
    public void AllowedReads_RenderCountsAndLinkEachTileToItsSurface()
    {
        Services.AddSingleton<IOpsHealthDataSource>(new StubHealthDataSource
        {
            Result = OperateSectionResult<OpsHealthView>.Allowed(HealthyView() with
            {
                Overall = new OperateStatus("degraded", "One alert is firing."),
            }),
        });
        Services.AddSingleton<IConsoleOpsFindingsClient>(new StubFindingsClient
        {
            Result = OperateSectionResult<OpsFindingsListResponse>.Allowed(new OpsFindingsListResponse
            {
                Findings = [new OpsFindingResponse { Id = "f-1", Severity = "Warning" }, new OpsFindingResponse { Id = "f-2", Severity = "Critical" }],
            }),
        });
        Services.AddSingleton<IConsoleApprovalInboxClient>(new StubInboxClient
        {
            Result = OperateSectionResult<ApprovalInboxSnapshot>.Allowed(
                new ApprovalInboxSnapshot(
                [
                    new ApprovalInboxItem(ApprovalTicketType.PublishData, Proposal("p-1", ConsoleProposalStatus.AwaitingApproval)),
                ])),
        });
        Services.AddSingleton<IConsoleProposalRealtimeClient>(new StubRealtimeClient());

        var cut = Render<OpsSummaryStrip>();

        var healthTile = cut.Find("[data-summary-tile='health']");
        Assert.Equal("/operate/health", healthTile.GetAttribute("href"));
        Assert.Contains("degraded", cut.Find("[data-summary-tile='health'] .console-status").TextContent);

        Assert.Equal("1", cut.Find("[data-summary-value='approvals']").TextContent.Trim());
        Assert.Equal("/inbox", cut.Find("[data-summary-tile='approvals']").GetAttribute("href"));

        Assert.Equal("2", cut.Find("[data-summary-value='findings']").TextContent.Trim());
        Assert.Equal("/operate/copilot", cut.Find("[data-summary-tile='findings']").GetAttribute("href"));

        Assert.Equal("/operate/health#health-breaches", cut.Find("[data-summary-tile='breaches']").GetAttribute("href"));
    }

    [Fact]
    public void HealthySnapshotWithAnOpenFinding_IsNotShownAsHealthy()
    {
        Services.AddSingleton<IOpsHealthDataSource>(new StubHealthDataSource
        {
            Result = OperateSectionResult<OpsHealthView>.Allowed(HealthyView()),
        });
        Services.AddSingleton<IConsoleOpsFindingsClient>(new StubFindingsClient
        {
            Result = OperateSectionResult<OpsFindingsListResponse>.Allowed(new OpsFindingsListResponse
            {
                Findings = [new OpsFindingResponse { Id = "job", Rule = "background-job-failed", Severity = "Warning" }],
            }),
        });

        var cut = Render<OpsSummaryStrip>();

        var pill = cut.Find("[data-summary-tile='health'] .console-status");
        Assert.Equal("degraded", pill.TextContent.Trim());
        Assert.Equal("1 open finding to review.", pill.GetAttribute("title"));
    }

    [Fact]
    public void HealthKpiStrip_ReplacesWithinTargetWithAnOpenFindingsLink()
    {
        var cut = Render<OperateHealthKpiStrip>(parameters => parameters
            .Add(strip => strip.View, HealthyView())
            .Add(strip => strip.OpenFindings, 2));

        Assert.DoesNotContain("within target", cut.Markup, StringComparison.Ordinal);
        var link = cut.Find("[data-health-open-findings] a");
        Assert.Equal("2 open findings", link.TextContent.Trim());
        Assert.Equal("/operate/copilot", link.GetAttribute("href"));
        Assert.Equal("degraded", cut.Find("[data-kpi='overall-health'] .console-status").TextContent.Trim());
    }

    [Fact]
    public void HealthKpiStrip_WithoutOpenFindingsStaysWithinTarget()
    {
        var cut = Render<OperateHealthKpiStrip>(parameters => parameters
            .Add(strip => strip.View, HealthyView())
            .Add(strip => strip.OpenFindings, 0));

        Assert.Contains("All monitored signals within target.", cut.Markup, StringComparison.Ordinal);
        Assert.Empty(cut.FindAll("[data-health-open-findings]"));
    }

    [Fact]
    public void NoServicesRegistered_RendersDegradedStateWithoutThrowing()
    {
        // The strip resolves every dependency optionally (GetService): a host (or render
        // harness) that registers none of the clients must get the honest degraded state —
        // health unavailable, counts em-dashed, approvals in manual mode — never a DI or
        // render exception (the PR #295 CI regression).
        var cut = Render<OpsSummaryStrip>();

        Assert.Equal("Unavailable", cut.Find("[data-summary-unavailable='health']").TextContent.Trim());
        Assert.Equal("—", cut.Find("[data-summary-value='approvals']").TextContent.Trim());
        Assert.Equal("—", cut.Find("[data-summary-value='findings']").TextContent.Trim());
        Assert.Equal("—", cut.Find("[data-summary-value='breaches']").TextContent.Trim());

        var liveness = cut.Find("[data-summary-liveness]");
        Assert.DoesNotContain("is-live", liveness.ClassList);
        Assert.Contains("manual refresh", liveness.TextContent);
    }

    [Fact]
    public void DeniedReads_RenderHonestUnavailableNeverAFabricatedZero()
    {
        Services.AddSingleton<IOpsHealthDataSource>(new StubHealthDataSource
        {
            Result = OperateSectionResult<OpsHealthView>.Denied(OperateSectionStatus.Unavailable, "n/a"),
        });
        Services.AddSingleton<IConsoleOpsFindingsClient>(new StubFindingsClient
        {
            Result = OperateSectionResult<OpsFindingsListResponse>.Denied(OperateSectionStatus.Unavailable, "n/a"),
        });
        Services.AddSingleton<IConsoleApprovalInboxClient>(new StubInboxClient
        {
            Result = OperateSectionResult<ApprovalInboxSnapshot>.Denied(OperateSectionStatus.Unavailable, "n/a"),
        });
        Services.AddSingleton<IConsoleProposalRealtimeClient>(new StubRealtimeClient());

        var cut = Render<OpsSummaryStrip>();

        Assert.Equal("Unavailable", cut.Find("[data-summary-unavailable='health']").TextContent.Trim());
        Assert.Equal("—", cut.Find("[data-summary-value='approvals']").TextContent.Trim());
        Assert.Equal("—", cut.Find("[data-summary-value='findings']").TextContent.Trim());
        Assert.Equal("—", cut.Find("[data-summary-value='breaches']").TextContent.Trim());
    }

    [Fact]
    public void OpenFindings_CountsOnlyWarningAndCritical_AndBreachTileLinksToTheBreachSummary()
    {
        var notices = Enumerable.Range(0, 18).Select(index => new OpsFindingResponse
        {
            Id = $"notice-{index}",
            Rule = "alarm-recovered",
            Severity = "Info",
            Title = "An infrastructure alarm recovered"
        });
        var warning = new OpsFindingResponse { Id = "latency", Rule = "serving-latency-slo-breach", Severity = "Warning", Title = "Slow" };
        var unreported = new OpsFindingResponse { Id = "unreported", Rule = "deployment-completed", Severity = "", Title = "Deployed" };
        var unrecognized = new OpsFindingResponse { Id = "unrecognized", Rule = "deployment-completed", Severity = "Notice", Title = "Deployed" };
        Services.AddSingleton<IConsoleOpsFindingsClient>(new StubFindingsClient
        {
            Result = OperateSectionResult<OpsFindingsListResponse>.Allowed(new OpsFindingsListResponse { Findings = [.. notices, warning, unreported, unrecognized] }),
        });

        var cut = Render<OpsSummaryStrip>();

        Assert.Equal("1", cut.Find("[data-summary-value='findings']").TextContent.Trim());
        Assert.EndsWith("operate/health#health-breaches", cut.Find("[data-summary-tile='breaches']").GetAttribute("href"), StringComparison.Ordinal);
    }

    [Fact]
    public void RealtimeConnected_ShowsLiveNotManual()
    {
        Services.AddSingleton<IOpsHealthDataSource>(new StubHealthDataSource
        {
            Result = OperateSectionResult<OpsHealthView>.Allowed(HealthyView()),
        });
        Services.AddSingleton<IConsoleOpsFindingsClient>(new StubFindingsClient
        {
            Result = OperateSectionResult<OpsFindingsListResponse>.Allowed(new OpsFindingsListResponse { Findings = [] }),
        });
        Services.AddSingleton<IConsoleApprovalInboxClient>(new StubInboxClient
        {
            Result = OperateSectionResult<ApprovalInboxSnapshot>.Allowed(ApprovalInboxSnapshot.Empty),
        });
        Services.AddSingleton<IConsoleProposalRealtimeClient>(new StubRealtimeClient { Connected = true });

        var cut = Render<OpsSummaryStrip>();

        var liveness = cut.Find("[data-summary-liveness]");
        Assert.Contains("is-live", liveness.ClassList);
        Assert.Contains("Approvals live", liveness.TextContent);
    }

    [Fact]
    public async Task ProposalChangedEvent_RefreshesTheAwaitingApprovalsCountWithoutPolling()
    {
        var inbox = new StubInboxClient
        {
            Result = OperateSectionResult<ApprovalInboxSnapshot>.Allowed(ApprovalInboxSnapshot.Empty),
        };
        var realtime = new StubRealtimeClient();

        Services.AddSingleton<IOpsHealthDataSource>(new StubHealthDataSource
        {
            Result = OperateSectionResult<OpsHealthView>.Allowed(HealthyView()),
        });
        Services.AddSingleton<IConsoleOpsFindingsClient>(new StubFindingsClient
        {
            Result = OperateSectionResult<OpsFindingsListResponse>.Allowed(new OpsFindingsListResponse { Findings = [] }),
        });
        Services.AddSingleton<IConsoleApprovalInboxClient>(inbox);
        Services.AddSingleton<IConsoleProposalRealtimeClient>(realtime);

        var cut = Render<OpsSummaryStrip>();
        Assert.Equal("0", cut.Find("[data-summary-value='approvals']").TextContent.Trim());

        // A live pending-approval event arrives; the queue now has one awaiting item.
        inbox.Result = OperateSectionResult<ApprovalInboxSnapshot>.Allowed(
            new ApprovalInboxSnapshot([new ApprovalInboxItem(ApprovalTicketType.PublishData, Proposal("p-9", ConsoleProposalStatus.AwaitingApproval))]));
        await cut.InvokeAsync(() => realtime.RaiseProposalChanged(new ConsoleProposalEvent(
            ConsoleProposalEventKind.Pending,
            "p-9",
            ConsoleProposalKind.MetadataRelease,
            ConsoleProposalStatus.AwaitingApproval,
            "tester",
            ConsoleProposalRisk.Low,
            DateTimeOffset.Parse("2026-07-07T09:00:00Z"))));

        cut.WaitForAssertion(() =>
            Assert.Equal("1", cut.Find("[data-summary-value='approvals']").TextContent.Trim()));
    }

    [Fact]
    public void FailedReads_SurfaceExplicitErrorAffordance_WithRetry_NamingSource()
    {
        // console#308: a backend-down read (Unavailable) surfaces an explicit, retryable error
        // affordance naming the failing source — not just an em-dashed cell — on the health strip.
        Services.AddSingleton<IOpsHealthDataSource>(new StubHealthDataSource
        {
            Result = OperateSectionResult<OpsHealthView>.Denied(OperateSectionStatus.Unavailable, "500 from admin API."),
        });
        Services.AddSingleton<IConsoleApprovalInboxClient>(new StubInboxClient
        {
            Result = OperateSectionResult<ApprovalInboxSnapshot>.Denied(OperateSectionStatus.Unavailable, "500 from admin API."),
        });
        Services.AddSingleton<IConsoleProposalRealtimeClient>(new StubRealtimeClient());

        var cut = Render<OpsSummaryStrip>();

        var error = cut.Find("[data-summary-error]");
        Assert.Contains("Couldn't reach", error.TextContent, StringComparison.Ordinal);
        Assert.NotNull(cut.Find("[data-summary-retry]"));
        // Never loaded successfully yet -> the persistent last-refreshed marker says so.
        Assert.Contains("Never loaded", cut.Find("[data-summary-last-refreshed]").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Retry_AfterError_ClearsErrorAffordance_AndShowsHealth()
    {
        var health = new StubHealthDataSource
        {
            Result = OperateSectionResult<OpsHealthView>.Denied(OperateSectionStatus.Unavailable, "500 from admin API."),
        };
        Services.AddSingleton<IOpsHealthDataSource>(health);
        Services.AddSingleton<IConsoleProposalRealtimeClient>(new StubRealtimeClient());

        var cut = Render<OpsSummaryStrip>();
        Assert.NotNull(cut.Find("[data-summary-error]"));

        // The backend recovers; a Retry re-reads and clears the error affordance.
        health.Result = OperateSectionResult<OpsHealthView>.Allowed(HealthyView());
        cut.Find("[data-summary-retry]").Click();

        cut.WaitForAssertion(() =>
        {
            Assert.Empty(cut.FindAll("[data-summary-error]"));
            Assert.Contains("healthy", cut.Find("[data-summary-tile='health'] .console-status").TextContent, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void Reconnect_FlipsManualToLive_WithoutReload()
    {
        // console#309: the approvals liveness flips on reconnect with no page reload, driven by
        // the shared realtime state-changed seam.
        Services.AddSingleton<IOpsHealthDataSource>(new StubHealthDataSource
        {
            Result = OperateSectionResult<OpsHealthView>.Allowed(HealthyView()),
        });
        var realtime = new StubRealtimeClient { Connected = false };
        Services.AddSingleton<IConsoleProposalRealtimeClient>(realtime);

        var cut = Render<OpsSummaryStrip>();
        Assert.DoesNotContain("is-live", cut.Find("[data-summary-liveness]").ClassList);

        cut.InvokeAsync(() => realtime.SetState(ConsoleRealtimeConnectionState.Connected));

        cut.WaitForAssertion(() =>
        {
            var liveness = cut.Find("[data-summary-liveness]");
            Assert.Contains("is-live", liveness.ClassList);
            Assert.Contains("Approvals live", liveness.TextContent, StringComparison.Ordinal);
        });
    }

    private static ConsoleProposalSummary Proposal(string proposalId, ConsoleProposalStatus status) => new(
        ProposalId: proposalId,
        Kind: ConsoleProposalKind.MetadataRelease,
        Status: status,
        RequestedBy: "tester",
        RequestedByAgent: null,
        Summary: "Test proposal",
        RiskLevel: ConsoleProposalRisk.Low,
        CreatedAt: DateTimeOffset.Parse("2026-07-07T09:00:00Z"),
        UpdatedAt: DateTimeOffset.Parse("2026-07-07T09:00:00Z"));

    private static OpsHealthView HealthyView() => new(
        Overall: new OperateStatus("healthy", "All systems normal."),
        GeneratedAt: "2026-07-07 09:00 UTC",
        Health: new OpsHealthChecksView(new OperateStatus("healthy", ""), "10ms", []),
        ServingLatency: new OpsServingLatencyView("5 minutes", []),
        Geoprocessing: new OpsGpQueueView(0, true, new OperateStatus("healthy", ""), []),
        AlertDispatch: new OpsAlertDispatchView(new OperateStatus("healthy", ""), true, true, false, "n/a", "0", "0", false),
        Deploy: new OpsDeployReadinessView(
            new OperateStatus("healthy", ""), true, 0, 0,
            new OpsPlatformReleaseView("2026.07.1", true, true, new OperateStatus("healthy", ""), [])),
        Database: new OpsDatabaseView(
            new OperateMetricBar(10, "10%", new OperateStatus("healthy", ""), true),
            new OperateMetricBar(95, "95%", new OperateStatus("healthy", ""), true),
            new OperateMetricBar(0, "0%", new OperateStatus("healthy", ""), true),
            5, 0, 0));

    private sealed class StubHealthDataSource : IOpsHealthDataSource
    {
        public OperateSectionResult<OpsHealthView> Result { get; set; } =
            OperateSectionResult<OpsHealthView>.Denied(OperateSectionStatus.Unavailable, "n/a");

        public Task<OperateSectionResult<OpsHealthView>> GetSnapshotAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Result);

        public Task<OperateSectionResult<OpsHealthTrendView>> GetHistoryAsync(
            OpsHealthTrendRangeSelection selection, CancellationToken cancellationToken = default) =>
            Task.FromResult(OperateSectionResult<OpsHealthTrendView>.Denied(OperateSectionStatus.Unsupported, "n/a"));
    }

    private sealed class StubFindingsClient : IConsoleOpsFindingsClient
    {
        public OperateSectionResult<OpsFindingsListResponse> Result { get; set; } =
            OperateSectionResult<OpsFindingsListResponse>.Denied(OperateSectionStatus.Unavailable, "n/a");

        public Task<OperateSectionResult<OpsFindingsListResponse>> ListAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Result);

        public Task<OperateSectionResult<OpsFindingProposeResponse>> ProposeAsync(string findingId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("Not exercised by the summary strip.");
    }

    private sealed class StubInboxClient : IConsoleApprovalInboxClient
    {
        public OperateSectionResult<ApprovalInboxSnapshot> Result { get; set; } =
            OperateSectionResult<ApprovalInboxSnapshot>.Denied(OperateSectionStatus.Unavailable, "n/a");

        public Func<CancellationToken, Task<OperateSectionResult<ApprovalInboxSnapshot>>>? Read { get; set; }
        public int Reads { get; private set; }
        public Task<OperateSectionResult<ApprovalInboxSnapshot>> GetInboxAsync(
            string? status = null, string? kind = null, CancellationToken cancellationToken = default)
        {
            Reads++;
            return Read?.Invoke(cancellationToken) ?? Task.FromResult(Result);
        }
    }

    private sealed class StubRealtimeClient : IConsoleProposalRealtimeClient, IConsoleRealtimeCapabilityClient, IConsoleRealtimeRefreshClient
    {
        private ConsoleRealtimeConnectionState _state = ConsoleRealtimeConnectionState.NotConfigured;

        public bool Connected
        {
            get => _state == ConsoleRealtimeConnectionState.Connected;
            set => SetState(value ? ConsoleRealtimeConnectionState.Connected : ConsoleRealtimeConnectionState.NotConfigured);
        }

        public ConsoleRealtimeConnectionState ConnectionState => _state;

        public bool IsConnected => _state == ConsoleRealtimeConnectionState.Connected;

        public event Action<ConsoleProposalEvent>? ProposalChanged;
        public event Func<Task>? RefreshRequired;
        public async Task RaiseResetAsync()
        {
            if (RefreshRequired is { } handlers)
                foreach (Func<Task> handler in handlers.GetInvocationList()) await handler();
        }

        public event Action<ConsoleRealtimeConnectionState>? ConnectionStateChanged;

        public Task StartAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        public void RaiseProposalChanged(ConsoleProposalEvent evt) => ProposalChanged?.Invoke(evt);

        // Drives a connection-state transition (console#309), raising ConnectionStateChanged so
        // the strip can flip its liveness on reconnect without a reload.
        public void SetState(ConsoleRealtimeConnectionState state)
        {
            if (_state == state)
            {
                return;
            }

            _state = state;
            ConnectionStateChanged?.Invoke(state);
        }
    }
}
