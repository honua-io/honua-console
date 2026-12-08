using Bunit;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed class ConsoleCapabilityGateRenderTests
{
    [Fact]
    public void Gate_WhenAdvertised_RendersChildContent()
    {
        using var ctx = new BunitContext();
        ctx.Services.AddSingleton<IConsoleCapabilityManifest>(
            new ConsoleCapabilityManifest([ConsoleCapabilityKeys.Temporal]));

        var gate = ctx.Render<ConsoleCapabilityGate>(parameters => parameters
            .Add(p => p.Capability, ConsoleCapabilityKeys.Temporal)
            .AddChildContent("<div data-live=\"1\">live surface</div>"));

        Assert.Contains("live surface", gate.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("console-state-unsupported", gate.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void Gate_WhenNotAdvertised_RendersUnsupportedStateAndHidesChildContent()
    {
        using var ctx = new BunitContext();
        ctx.Services.AddSingleton<IConsoleCapabilityManifest>(new ConsoleCapabilityManifest());

        var gate = ctx.Render<ConsoleCapabilityGate>(parameters => parameters
            .Add(p => p.Capability, ConsoleCapabilityKeys.Temporal)
            .Add(p => p.Title, "Temporal is not available in this release")
            .AddChildContent("<div data-live=\"1\">live surface</div>"));

        Assert.Contains("console-state-unsupported", gate.Markup, StringComparison.Ordinal);
        Assert.Contains("Temporal is not available in this release", gate.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("live surface", gate.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void TemporalPage_WhenCapabilityNotAdvertised_RendersUnsupportedNotViewer()
    {
        using var ctx = new BunitContext();
        ctx.AddConsoleNotifications();
        ctx.Services.AddSingleton<ITemporalCapabilityClient, UnsupportedTemporalCapabilityClient>();
        ctx.Services.AddSingleton<IConsoleCapabilityManifest>(new ConsoleCapabilityManifest());

        var page = ctx.Render<OperateTemporalPage>();

        Assert.Contains("Temporal is not available in this release", page.Markup, StringComparison.Ordinal);
        // The deferred viewer never renders behind the unsupported state.
        Assert.DoesNotContain("Temporal capability is not bound", page.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("<table", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void SyncPage_WhenCapabilityNotAdvertised_RendersUnsupportedNotQueue()
    {
        using var ctx = new BunitContext();
        ctx.AddConsoleNotifications();
        ctx.Services.AddSingleton<ITemporalCapabilityClient, UnsupportedTemporalCapabilityClient>();
        ctx.Services.AddSingleton<IConsoleCapabilityManifest>(new ConsoleCapabilityManifest());

        var page = ctx.Render<OperateSyncPage>();

        Assert.Contains("Disconnected sync review is not available in this release", page.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("Sync conflict review is not bound", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void AlertRulesPage_WhenCapabilityNotAdvertised_RendersUnsupportedNotRuleList()
    {
        using var ctx = new BunitContext();
        ctx.Services.AddSingleton<IOperateAlertRulesDataSource, UnsupportedOperateAlertRulesDataSource>();
        ctx.Services.AddSingleton<IConsoleCapabilityManifest>(new ConsoleCapabilityManifest());

        var page = ctx.Render<OperateAlertRulesPage>();

        Assert.Contains("Realtime / geofence alerting is not available in this release", page.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("Alert rules are not bound", page.Markup, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(ConsoleCapabilityKeys.RealtimeAlerting, "experimental-disabled", "Alert rules are not turned on", "Capabilities:Experimental:alerts.geofence:Enabled")]
    [InlineData(ConsoleCapabilityKeys.RealtimeAlerting, "disabled-by-configuration", "Alert rules are not turned on", "Alerts:Enabled")]
    [InlineData(ConsoleCapabilityKeys.DisconnectedSync, "experimental-disabled", "Disconnected sync review is not turned on", "Capabilities:Experimental:sync.offline:Enabled")]
    [InlineData(ConsoleCapabilityKeys.CrossEnvironmentPromotion, "disabled-by-configuration", "Cross-environment releases are not turned on", "ControlPlane:DeployTargets")]
    [InlineData(ConsoleCapabilityKeys.SiemInvestigations, "disabled-by-configuration", "This feature is not turned on", "turn it on in the server configuration")]
    public void Gate_WhenConfigurationTurnsCapabilityOff_NamesTheFeatureAndTheSettingThatTurnsItOn(
        string capability, string reasonCode, string expectedTitle, string expectedSetting)
    {
        using var ctx = new BunitContext();
        ctx.Services.AddSingleton<IConsoleCapabilityManifest>(new SwitchedOffManifest(reasonCode));

        var gate = ctx.Render<ConsoleCapabilityGate>(parameters => parameters
            .Add(p => p.Capability, capability)
            .AddChildContent("<div data-live=\"1\">live surface</div>"));

        Assert.Contains(expectedTitle, gate.Markup, StringComparison.Ordinal);
        Assert.Contains("This feature is not turned on for this install.", gate.Markup, StringComparison.Ordinal);
        Assert.Contains(expectedSetting, gate.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("preview", gate.Markup, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("live surface", gate.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void Gate_WhenCapabilityIsOffForAnotherReason_KeepsThePageMessage()
    {
        using var ctx = new BunitContext();
        ctx.Services.AddSingleton<IConsoleCapabilityManifest>(new SwitchedOffManifest("license-required"));

        var gate = ctx.Render<ConsoleCapabilityGate>(parameters => parameters
            .Add(p => p.Capability, ConsoleCapabilityKeys.RealtimeAlerting)
            .Add(p => p.Title, "Realtime alerting is not available"));

        Assert.Contains("Realtime alerting is not available", gate.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("not turned on", gate.Markup, StringComparison.Ordinal);
    }

    private sealed class SwitchedOffManifest(string reasonCode) : IConsoleCapabilityManifest
    {
        public bool IsAdvertised(string capabilityKey) => false;

        public Task RefreshAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public CapabilityDescriptor? GetDescriptor(string capabilityKey) =>
            new() { Id = capabilityKey, Available = false, Supported = true, ReasonCode = reasonCode };
    }
}
