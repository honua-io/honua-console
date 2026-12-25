using Bunit;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed partial class OperateServerUpgradeCardTests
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
        // The card also works without these two services.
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

    [Theory]
    [InlineData("2026.1-rc.2", "2026.1-rc.3", "2026.1-rc.3 is newer than the running version 2026.1-rc.2.")]
    [InlineData("2026.1-rc.3", "2026.1", "2026.1 is newer than the running version 2026.1-rc.3.")]
    [InlineData("2026.1", "2026.1", "2026.1 is the same as the running version 2026.1.")]
    [InlineData("2026.1.1", "2026.1", "2026.1 is older than the running version 2026.1.1.")]
    [InlineData("0.0.0-trunk.842dd65d48b9", "2026.1", "2026.1 cannot be compared with the running version 0.0.0-trunk.842dd65d48b9.")]
    public void ComparesATypedVersionWithTheRunningOne(string running, string typed, string expected)
    {
        using var ctx = NewContext(new InMemoryConsoleServerVersionClient(Version(running)));
        var card = ctx.Render<OperateServerUpgradeCard>();
        card.WaitForElement("[data-target-version]").Input(typed);

        Assert.Equal(running, card.Find("[data-detected-version]").TextContent);
        Assert.Equal(expected, NormalizedText(card.Find("[data-version-comparison]")));
    }

    [Fact]
    public void StatesTheUpgradeStepsAndOffersNoUpgradeRequestWhenANewerVersionIsTyped()
    {
        using var ctx = NewContext(new InMemoryConsoleServerVersionClient(Version("2026.1-rc.3")));
        var card = ctx.Render<OperateServerUpgradeCard>();
        card.WaitForElement("[data-target-version]").Input("2026.1");

        AssertUpgradeStepsWithoutARequest(card);
    }

    [Fact]
    public void StatesTheUpgradeStepsAndOffersNoUpgradeRequestWhenTheVersionWasNotRead()
    {
        using var ctx = NewContext(new InMemoryConsoleServerVersionClient(OperateSectionStatus.Unavailable, "unreachable"));

        AssertUpgradeStepsWithoutARequest(ctx.Render<OperateServerUpgradeCard>());
    }

    private static void AssertUpgradeStepsWithoutARequest(IRenderedComponent<OperateServerUpgradeCard> card)
    {
        Assert.Equal(
            "Console does not create an upgrade here, and it cannot tell how this server was installed. Use the step for your installation:",
            NormalizedText(card.Find("[data-upgrade-steps] > p")));
        Assert.Equal(
            [
                "Make a database backup and check it first.",
                "Upgrade through each release in order. Start each upgrade only when the server is healthy.",
                "AWS Launch Stack: in CloudFormation, update the existing stack with the template of the new release. "
                    + "If ServerImageUri is set on the stack, clear it or set it to the image of the new release.",
                "Other installations: follow the upgrade guide.",
                "2026.1-rc.2 and earlier cannot be upgraded. Install the new release as a new installation.",
            ],
            card.FindAll("[data-upgrade-steps] li").Select(NormalizedText));
        Assert.Equal(
            "https://github.com/honua-io/honua-server/blob/trunk/docs/guides/deploy/upgrade-and-rollback.md",
            card.Find("[data-upgrade-guide]").GetAttribute("href"));
        Assert.Empty(card.FindAll("button"));
    }

    private static string NormalizedText(AngleSharp.Dom.IElement element) =>
        string.Join(' ', element.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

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
    public void PreflightBlocked_ExplainsTheCause_NoOverrideButton()
    {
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
            () => Assert.Equal("This server reports that it is not ready for a deploy.", card.Find("[data-preflight-blocked] > strong").TextContent),
            TimeSpan.FromSeconds(5));

        card.WaitForAssertion(
            () =>
            {
                Assert.Contains("pending contract migration script", card.Markup, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(card.FindAll("button"), b => b.TextContent.Contains("Override", StringComparison.OrdinalIgnoreCase));
            },
            TimeSpan.FromSeconds(5));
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
    public void UpgradeAlreadySucceededWhenOpened_IsNotCompared()
    {
        using var ctx = NewVerifyContext(Operation(DeployOperationLifecycle.Succeeded), Healthy("after"));

        var card = RenderVerifyCard(ctx);

        card.WaitForAssertion(
            () => Assert.Equal(
                "There is no health reading from before this operation, so nothing is compared.",
                NormalizedText(card.Find("[data-upgrade-not-compared]"))),
            TimeSpan.FromSeconds(5));
        Assert.Empty(card.FindAll("[data-upgrade-verify-summary]"));
    }

    [Fact]
    public async Task UpgradeThatSucceedsWhileOpen_IsComparedWithTheReadingTakenWhenItWasOpened()
    {
        using var ctx = NewVerifyContext(Operation(DeployOperationLifecycle.Submitted), WithOverall("critical"), Healthy("after"));
        var card = RenderVerifyCard(ctx);

        await ReportAsync(card, DeployOperationLifecycle.Succeeded);

        Assert.Equal(
            "Overall status critical healthy healthy There was a problem when the operation was opened, and none after it succeeded.",
            NormalizedText(card.Find("[data-verify-row='Overall status']")));
        Assert.Contains("requests that the earlier version served", card.Find("[data-verify-period]").TextContent, StringComparison.Ordinal);
        Assert.Empty(card.FindAll("[data-upgrade-not-compared]"));
    }

    [Theory]
    [InlineData("critical", "critical", "There was a problem when the operation was opened, and also after it succeeded.")]
    [InlineData("healthy", "critical", "There was no problem when the operation was opened, but there was one after it succeeded.")]
    [InlineData("critical", "healthy", "There was a problem when the operation was opened, and none after it succeeded.")]
    [InlineData("healthy", "unknown", "Not known after the upgrade.")]
    [InlineData("unknown", "critical", "There was a problem after it succeeded. It was not known when the operation was opened.")]
    public void VerifyVerdict_IsAboutTheStateAfterTheUpgrade(string before, string after, string description)
    {
        var summary = OperateUpgradeVerifySummaryData.Build(WithOverall(before), WithOverall(after));

        var row = Assert.Single(summary.Rows, row => row.Label == "Overall status");
        Assert.Equal((after, description), (row.Verdict.Label, row.Verdict.Description));
    }

    [Theory]
    [InlineData("Overall status")]
    [InlineData("Health checks")]
    [InlineData("Alert dispatch")]
    [InlineData("Server error rate")]
    public void VerifyVerdict_IsNotHealthyWithoutAnEarlierReading(string label)
    {
        var summary = OperateUpgradeVerifySummaryData.Build(
            OperateSectionResult<OpsHealthView>.Denied(OperateSectionStatus.Unavailable, "unreachable"), Healthy("after"));

        var row = Assert.Single(summary.Rows, row => row.Label == label);
        Assert.Equal(
            ("unknown", "No problem reported after it succeeded. It was not known when the operation was opened."),
            (row.Verdict.Label, row.Verdict.Description));
    }

    [Theory]
    [InlineData("critical", "healthy", "1 -> 0: healthy. Fell from 1 to 0.")]
    [InlineData("healthy", "healthy", "0 -> 0: healthy. None when the operation was opened or after it succeeded.")]
    [InlineData("critical", "unknown", "1 -> 0, 1 not known: unknown. Not compared. 6 signals are counted. Not known when opened: 0. Not known after it succeeded: 1.")]
    [InlineData("unknown", "healthy", "0, 1 not known -> 0: unknown. Not compared. 6 signals are counted. Not known when opened: 1. Not known after it succeeded: 0.")]
    [InlineData("unknown", "critical", "0, 1 not known -> 1: warning. Not compared. 6 signals are counted. Not known when opened: 1. Not known after it succeeded: 0.")]
    public void BreachVerdict_NeedsEveryCountedSignalBeforeAndAfter(string before, string after, string expected)
    {
        var row = BreachRow(WithAlerts(before), WithAlerts(after));

        Assert.Equal(expected, $"{row.Before} -> {row.After}: {row.Verdict.Label}. {row.Verdict.Description}");
    }

    [Fact]
    public void BreachVerdict_CountsAProtocolWithoutARowAfterTheUpgradeAsNotKnown()
    {
        var row = BreachRow(WithProtocol("critical"), Healthy("after"));

        Assert.Equal(
            ("unknown", "Not compared. 7 signals are counted. Not known when opened: 0. Not known after it succeeded: 1."),
            (row.Verdict.Label, row.Verdict.Description));
    }

    private static OperateUpgradeVerifyRow BreachRow(
        OperateSectionResult<OpsHealthView> before, OperateSectionResult<OpsHealthView> after) =>
        Assert.Single(OperateUpgradeVerifySummaryData.Build(before, after).Rows, row => row.Label == "SLO breaches");

    private static OperateSectionResult<OpsHealthView> WithAlerts(string label)
    {
        var view = Healthy("reading").Value!;
        return OperateSectionResult<OpsHealthView>.Allowed(
            view with { AlertDispatch = view.AlertDispatch with { Status = new OperateStatus(label, "reading") } });
    }

    private static OperateSectionResult<OpsHealthView> WithProtocol(string label) => OperateSectionResult<OpsHealthView>.Allowed(
        Healthy("reading").Value! with
        {
            ServingLatency = new("window", [.. Healthy("reading").Value!.ServingLatency.Rows, new("tiles", 1, 0, "0%", "1ms", "1ms", "1ms", "1ms", new OperateStatus(label, "reading"))]),
        });

    private static OperateSectionResult<OpsHealthView> WithOverall(string label) =>
        OperateSectionResult<OpsHealthView>.Allowed(Healthy("reading").Value! with { Overall = new OperateStatus(label, "reading") });

    private static DeployOperationProposal Operation(DeployOperationLifecycle lifecycle) =>
        SubmittedUpgrade("upgrade-verify-op") with { Lifecycle = lifecycle, RawStatus = lifecycle.ToString() };

    private static Task ReportAsync(IRenderedComponent<OperateServerUpgradeCard> card, DeployOperationLifecycle state)
    {
        var panel = card.WaitForComponent<OperateDeploymentApprovalPanel>().Instance;
        return card.InvokeAsync(() => panel.OnStatusChanged.InvokeAsync(Operation(state)));
    }

    private static BunitContext NewVerifyContext(
        DeployOperationProposal operation, params OperateSectionResult<OpsHealthView>[] readings) => NewContext(
        new InMemoryConsoleServerVersionClient(Version("1.4.2")),
        new InMemoryConsoleDeployApprovalClient([operation]),
        healthDataSource: new SequencedHealthDataSource(readings));

    private static IRenderedComponent<OperateServerUpgradeCard> RenderVerifyCard(BunitContext ctx) =>
        ctx.Render<OperateServerUpgradeCard>(p => p.Add(x => x.UpgradeOperationId, "upgrade-verify-op"));

    private static OperateSectionResult<OpsHealthView> Healthy(string tag) => OperateSectionResult<OpsHealthView>.Allowed(
        new OpsHealthView(
            Overall: new OperateStatus("healthy", tag),
            GeneratedAt: "now",
            Health: new OpsHealthChecksView(new OperateStatus("healthy", tag), "1ms", []),
            ServingLatency: new OpsServingLatencyView("window", [new("features", 100, 0, "0%", "1ms", "1ms", "1ms", "1ms", new OperateStatus("healthy", tag))]),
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
