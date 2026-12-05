using Bunit;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed class OperateServerUpgradeCardTests
{
    [Fact]
    public void Preflight_ShowsOnlyObservedServingRevision()
    {
        const string json = """
            {"status":"ready","readyForCoordinatedDeploy":true,"message":"ready",
             "platformRelease":{"releaseDeclared":true,"isCoVersioned":false,
             "serving":[{"id":"compose-local","observationStatus":"observed",
             "observedImageId":"sha256:live-image","serverVersion":"2026.1-live"},
             {"id":"unavailable","observationStatus":"unavailable",
             "effectiveArtifactReference":"configured-only"}]}}
            """;
        var wire = System.Text.Json.JsonSerializer.Deserialize<Honua.Console.Contracts.DeployPreflightResponse>(json)!;
        var result = OperateSectionResult<DeployPreflightView>.Allowed(DeployPreflightMapper.Map(wire));
        using var ctx = new BunitContext();
        var panel = ctx.Render<OperateDeployPreflightPanel>(parameters => parameters.Add(p => p.Result, result));
        Assert.Contains("sha256:live-image", panel.Markup);
        Assert.Contains("2026.1-live", panel.Markup);
        Assert.Contains("Serving observation unavailable", panel.Markup);
        Assert.DoesNotContain("configured-only", panel.Markup);
    }

    [Fact]
    public void Preflight_ShowsTheOneTimeApprovalCodeAndNoEnforcementSwitch()
    {
        const string json = """
            {"status":"blocked","readyForCoordinatedDeploy":false,"message":"blocked",
             "migration":{"pendingScripts":["094_Contract"],"contractApprovalNonce":"approve-7f3a"}}
            """;
        var wire = System.Text.Json.JsonSerializer.Deserialize<Honua.Console.Contracts.DeployPreflightResponse>(json)!;
        var result = OperateSectionResult<DeployPreflightView>.Allowed(DeployPreflightMapper.Map(wire));
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        var panel = ctx.Render<OperateDeployPreflightPanel>(parameters => parameters.Add(p => p.Result, result));
        Assert.Equal("approve-7f3a", panel.Find("[data-preflight-approval-code] code").TextContent);
        Assert.DoesNotContain("Enforce=false", panel.Markup);
        Assert.DoesNotContain("=true", panel.Markup);
    }

    private static ServerVersionInfo Version(string version) => new(
        ServerVersion: version,
        ApiVersion: "v1",
        MetadataApiVersion: "v2",
        MetadataSchemaVersion: "2",
        DeploymentEnvironment: "staging",
        ObservedAt: DateTimeOffset.UtcNow);

    private static BunitContext NewContext(
        IConsoleServerVersionClient versionClient,
        IConsoleDeployApprovalClient? approvalClient = null,
        IConsoleDeployOperationsClient? deployOperationsClient = null,
        IOpsHealthDataSource? healthDataSource = null)
    {
        var ctx = new BunitContext();
        ctx.JSInterop.SetupModule(ConsoleOverlayFocusTrap.ModulePath).Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton(versionClient);
        ctx.Services.AddSingleton(approvalClient ?? new InMemoryConsoleDeployApprovalClient());
        // console#290: both are resolved OPTIONALLY (GetService) by the card, so most existing
        // tests below intentionally leave them unregistered — the card degrades by skipping the
        // preflight gate / verify summary, exactly like a host that has not wired them up.
        if (deployOperationsClient is not null)
        {
            ctx.Services.AddSingleton(deployOperationsClient);
        }

        if (healthDataSource is not null)
        {
            ctx.Services.AddSingleton(healthDataSource);
        }

        return ctx;
    }

    [Fact]
    public void DetectsCurrentVersion_AndShowsUpgradeAvailable_WhenTargetIsBehind()
    {
        using var ctx = NewContext(new InMemoryConsoleServerVersionClient(Version("1.4.2")));

        var card = ctx.Render<OperateServerUpgradeCard>();

        card.WaitForAssertion(
            () => Assert.Contains("1.4.2", card.Find("[data-detected-version]").TextContent, StringComparison.Ordinal),
            TimeSpan.FromSeconds(5));

        // Enter a newer target version -> the path renders "upgrade available" and Plan is enabled.
        card.Find("[data-target-version]").Input("1.5.0");

        card.WaitForAssertion(
            () =>
            {
                Assert.Equal("upgrade available", card.Find("[data-upgrade-state]").TextContent.Trim());
                Assert.False(card.Find("[data-plan-upgrade]").HasAttribute("disabled"));
                // No gate callout for a real upgrade.
                Assert.Empty(card.FindAll("[data-upgrade-gate]"));
            },
            TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void VersionMismatchGate_BlocksProceed_WhenAlreadyCurrent()
    {
        using var ctx = NewContext(new InMemoryConsoleServerVersionClient(Version("1.5.0")));

        var card = ctx.Render<OperateServerUpgradeCard>();

        card.WaitForAssertion(
            () => Assert.NotNull(card.Find("[data-target-version]")),
            TimeSpan.FromSeconds(5));

        card.Find("[data-target-version]").Input("1.5.0");

        card.WaitForAssertion(
            () =>
            {
                Assert.Equal("already current", card.Find("[data-upgrade-state]").TextContent.Trim());
                // The gate callout is shown and the Plan button is disabled.
                Assert.NotNull(card.Find("[data-upgrade-gate]"));
                Assert.True(card.Find("[data-plan-upgrade]").HasAttribute("disabled"));
            },
            TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void VersionMismatchGate_BlocksProceed_WhenRequestedIsOlder_Downgrade()
    {
        using var ctx = NewContext(new InMemoryConsoleServerVersionClient(Version("1.6.0")));

        var card = ctx.Render<OperateServerUpgradeCard>();

        card.WaitForAssertion(
            () => Assert.NotNull(card.Find("[data-target-version]")),
            TimeSpan.FromSeconds(5));

        card.Find("[data-target-version]").Input("1.5.0");

        card.WaitForAssertion(
            () =>
            {
                Assert.Equal("newer than requested", card.Find("[data-upgrade-state]").TextContent.Trim());
                Assert.Contains("downgrade", card.Find("[data-upgrade-gate]").TextContent, StringComparison.OrdinalIgnoreCase);
                Assert.True(card.Find("[data-plan-upgrade]").HasAttribute("disabled"));
            },
            TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void WhenVersionUndetectable_RendersMissingBinding_AndNoUpgradeForm()
    {
        using var ctx = NewContext(new InMemoryConsoleServerVersionClient(
            OperateSectionStatus.Unsupported,
            "Server-version detection is not configured for this Console build."));

        var card = ctx.Render<OperateServerUpgradeCard>();

        card.WaitForAssertion(
            () =>
            {
                Assert.Contains("not configured", card.Markup, StringComparison.OrdinalIgnoreCase);
                // No version-entry form is offered against unknown data.
                Assert.Empty(card.FindAll("[data-target-version]"));
            },
            TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void HidesGitOpsPlumbing_BehindDetailsToggle()
    {
        using var ctx = NewContext(new InMemoryConsoleServerVersionClient(Version("1.4.2")));

        var card = ctx.Render<OperateServerUpgradeCard>();

        card.WaitForAssertion(
            () =>
            {
                // The plumbing copy lives inside a <details> element, not on the primary surface.
                var details = card.Find("details.operate-upgrade-details");
                Assert.Contains("gitops", details.TextContent, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("/api/v1/capabilities/manifest", details.TextContent, StringComparison.Ordinal);
            },
            TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void WhenUpgradeOperationInFlight_RendersGovernedOutcomePanel_WithRollback()
    {
        var approvalClient = new InMemoryConsoleDeployApprovalClient([SubmittedUpgrade("upgrade-op")]);
        using var ctx = NewContext(new InMemoryConsoleServerVersionClient(Version("1.4.2")), approvalClient);

        var card = ctx.Render<OperateServerUpgradeCard>(p => p
            .Add(x => x.UpgradeOperationId, "upgrade-op"));

        // The governed outcome surface (the shared approval panel) is shown for the in-flight
        // upgrade, offering rollback. The data-affecting rollback must require explicit confirm.
        card.WaitForAssertion(
            () => Assert.NotNull(card.Find("button.operate-deploy-rollback-button")),
            TimeSpan.FromSeconds(5));

        card.Find("button.operate-deploy-rollback-button").Click();
        card.WaitForAssertion(
            () => Assert.NotNull(card.Find(".operate-deploy-confirm")),
            TimeSpan.FromSeconds(5));

        card.Find("button.console-button-danger").Click();
        card.WaitForAssertion(
            () => Assert.Contains("rollback requested", card.Markup, StringComparison.Ordinal),
            TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void PreflightBlocked_GatesPlanUpgrade_WithClearExplanation_NoOverrideButton()
    {
        // console#290 AC3: pending contract scripts block submit with a clear explanation, and
        // there is no override button (no gateway-mediated override actuator exists today —
        // see OperateDeployPreflightPanel's remarks).
        var preflight = OperateSectionResult<DeployPreflightView>.Allowed(new DeployPreflightView(
            Status: new OperateStatus("warning", "not ready"),
            ReadyForCoordinatedDeploy: false,
            Message: "not ready",
            DiagnosticsIncluded: true,
            UpgradeRequired: true,
            PlanAvailable: true,
            PendingScripts: ["020_contract_change.sql"],
            ExecutedButNotDiscoveredScripts: [],
            PlanError: null,
            DatabaseCompatible: true,
            DatabaseWarnings: [],
            DatabaseErrorMessage: null,
            PlatformReleaseDeclared: false,
            PlatformReleaseCoVersioned: true,
            SkewedPlaneIds: []));
        var deployOperationsClient = new InMemoryConsoleDeployOperationsClient(preflight: preflight);

        using var ctx = NewContext(
            new InMemoryConsoleServerVersionClient(Version("1.4.2")),
            deployOperationsClient: deployOperationsClient);

        var card = ctx.Render<OperateServerUpgradeCard>();

        card.WaitForAssertion(
            () => Assert.NotNull(card.Find("[data-preflight-blocked]")),
            TimeSpan.FromSeconds(5));

        card.Find("[data-target-version]").Input("1.5.0");

        card.WaitForAssertion(
            () =>
            {
                Assert.Contains("pending contract migration script", card.Markup, StringComparison.OrdinalIgnoreCase);
                Assert.True(card.Find("[data-plan-upgrade]").HasAttribute("disabled"));
                // No override button: the override path is operator/infra guidance text only.
                Assert.DoesNotContain(card.FindAll("button"), b => b.TextContent.Contains("Override", StringComparison.OrdinalIgnoreCase));
            },
            TimeSpan.FromSeconds(5));

        card.Find("[data-plan-upgrade]").Click();
        // The gated click never sets "planned" — no fabricated upgrade proceeds.
        Assert.Empty(card.FindAll(".operate-upgrade-planned"));
    }

    [Fact]
    public void BackupStatus_IsHiddenWithoutAPreflightRead()
    {
        using var ctx = NewContext(new InMemoryConsoleServerVersionClient(Version("1.4.2")));

        var card = ctx.Render<OperateServerUpgradeCard>();

        card.WaitForAssertion(() => Assert.Empty(card.FindAll("[data-backup-status]")), TimeSpan.FromSeconds(5));
    }

    [Theory]
    [InlineData("""{"configured":false}""", "No pre-migration backup command is configured")]
    [InlineData("""{"configured":true,"requiredForPendingSet":false}""", "does not require it")]
    [InlineData("""{"configured":true,"requiredForPendingSet":true,"ranForPendingSet":false}""", "A backup runs before")]
    [InlineData("""{"configured":true,"requiredForPendingSet":true,"ranForPendingSet":true,"succeeded":true}""", "succeeded")]
    [InlineData("""{"configured":true,"requiredForPendingSet":true,"ranForPendingSet":true,"succeeded":false,"outcome":"exit 2"}""", "failed (exit 2)")]
    public void BackupStatus_DescribesTheServersBackupHook(string hookJson, string expected)
    {
        var hook = System.Text.Json.JsonSerializer.Deserialize<Honua.Console.Contracts.DeployPreflightBackupHookResponse>(hookJson)!;

        Assert.Contains(expected, DeployBackupHookPresentation.Describe(hook), StringComparison.Ordinal);
    }

    [Fact]
    public void UpgradeOperationBoundAsSucceeded_RendersBeforeAfterVerifySummary()
    {
        // console#290 addendum item 1b: once the bound operation reports Succeeded, the card
        // captures an "after" health snapshot and renders the before/after verify summary —
        // "you upgraded; here's the proof it's healthy" instead of upgrading on faith.
        var succeededClient = new InMemoryConsoleDeployApprovalClient(
            [SubmittedUpgrade("upgrade-verify-op") with { Lifecycle = DeployOperationLifecycle.Succeeded, RawStatus = "Succeeded" }]);
        var healthDataSource = new SequencedHealthDataSource(Healthy("before"), Healthy("after"));

        using var ctx = NewContext(
            new InMemoryConsoleServerVersionClient(Version("1.4.2")),
            succeededClient,
            healthDataSource: healthDataSource);

        var card = ctx.Render<OperateServerUpgradeCard>(p => p
            .Add(x => x.UpgradeOperationId, "upgrade-verify-op"));

        card.WaitForAssertion(
            () =>
            {
                Assert.NotNull(card.Find("[data-upgrade-verify-summary]"));
                Assert.Contains("Before / after health snapshot", card.Markup, StringComparison.Ordinal);
            },
            TimeSpan.FromSeconds(5));
    }

    private static OperateSectionResult<OpsHealthView> Healthy(string tag) => OperateSectionResult<OpsHealthView>.Allowed(
        new OpsHealthView(
            Overall: new OperateStatus("healthy", tag),
            GeneratedAt: "now",
            Health: new OpsHealthChecksView(new OperateStatus("healthy", tag), "1ms", []),
            ServingLatency: new OpsServingLatencyView("window", []),
            Geoprocessing: new OpsGpQueueView(0, true, new OperateStatus("healthy", tag), []),
            AlertDispatch: new OpsAlertDispatchView(new OperateStatus("healthy", tag), true, true, false, "never", "0", "0", false),
            Deploy: new OpsDeployReadinessView(new OperateStatus("healthy", tag), true, 0, 0,
                new OpsPlatformReleaseView("not declared", false, false, new OperateStatus("healthy", tag), [])),
            Database: new OpsDatabaseView(
                new OperateMetricBar(10, "10%", new OperateStatus("healthy", tag), true),
                new OperateMetricBar(95, "95%", new OperateStatus("healthy", tag), true),
                new OperateMetricBar(0.1, "0.1%", new OperateStatus("healthy", tag), true),
                5, 0, 0)));

    private sealed class SequencedHealthDataSource(params OperateSectionResult<OpsHealthView>[] results) : IOpsHealthDataSource
    {
        private int _index;

        public Task<OperateSectionResult<OpsHealthView>> GetSnapshotAsync(CancellationToken cancellationToken = default)
        {
            var result = results[Math.Min(_index, results.Length - 1)];
            _index++;
            return Task.FromResult(result);
        }

        public Task<OperateSectionResult<OpsHealthTrendView>> GetHistoryAsync(
            OpsHealthTrendRangeSelection selection, CancellationToken cancellationToken = default) =>
            Task.FromResult(OperateSectionResult<OpsHealthTrendView>.Denied(OperateSectionStatus.Unsupported, "n/a"));
    }

    private static DeployOperationProposal SubmittedUpgrade(string operationId) => new(
        OperationId: operationId,
        Lifecycle: DeployOperationLifecycle.Submitted,
        RawStatus: "Submitted",
        Kind: "Deploy",
        Priority: "normal",
        Service: "honua-server",
        Environment: "staging",
        DesiredRevision: "1.5.0",
        CurrentRevision: "1.4.2",
        Action: "deploy",
        ChangeSummary: "Upgrade honua-server to 1.5.0.",
        RequestedBy: "honua-devops",
        Reason: "server upgrade",
        PrUrl: "https://git.example/pr/upgrade",
        CommitSha: "def456",
        Evidence: [new DeployOperationEvidenceLink("deploy-plan", "plan:upgrade", null)],
        RollbackPlan: new DeployOperationRollbackSummary(
            GitOpsRollbackClassification.SnapshotRequired,
            IsDataAffecting: true,
            RequiresExplicitApproval: true,
            Steps: ["restore prior image"],
            EvidenceRequired: ["image-digest"],
            ApprovalPolicyRef: "policy/rollback-server"),
        Warnings: [],
        BlockingReasons: [],
        CreatedAt: DateTimeOffset.UtcNow.AddMinutes(-3),
        UpdatedAt: DateTimeOffset.UtcNow.AddMinutes(-1));
}
