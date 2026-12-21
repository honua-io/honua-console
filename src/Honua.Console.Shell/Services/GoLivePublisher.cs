using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

public sealed class GoLivePublisher(IServiceConfigurationOperation serviceConfiguration)
{
    // Matches honua-server's administrator role, so a private service stays readable by operators.
    private const string AdminRole = "admin";

    public async Task<GoLiveAttempt> ApplyAsync(GoLiveIntent intent, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(intent);

        var current = await serviceConfiguration.GetSettingsAsync(intent.ServiceName, cancellationToken)
            .ConfigureAwait(false);
        if (!current.Bound || !current.HasSameProtocolsAndAccess(intent.ReviewedSettings))
        {
            return new GoLiveAttempt(current, Outcome: null);
        }

        var applied = await ApplyProtocolsAsync(intent, cancellationToken).ConfigureAwait(false);
        var visibility = await ApplyVisibilityAsync(intent, cancellationToken).ConfigureAwait(false);
        var updated = await serviceConfiguration.GetSettingsAsync(intent.ServiceName, cancellationToken)
            .ConfigureAwait(false);
        var protocols = ServedAfterwards(applied, updated);
        var outcome = new GoLiveOutcome
        {
            Protocols = ResultsFor(intent.Plans, protocols, enabled => enabled ? Live : NotEnabled),
            TurnedOff = ResultsFor(intent.TurningOff, protocols, enabled => enabled ? StillEnabled : TurnedOff),
            Visibility = visibility,
            Layer = intent.LayerEnabled ? LayerEnabled : LayerDisabled,
        };
        return new GoLiveAttempt(updated, outcome);
    }

    // The read-back is what honua-server serves now, so it decides each protocol's result when it is available.
    private static ServiceConfigurationResult ServedAfterwards(ServiceConfigurationResult applied, ServiceSettingsView updated) =>
        applied.Succeeded && updated.Bound ? applied with { EnabledProtocols = updated.EnabledProtocols } : applied;

    private static readonly GoLiveStepResult VisibilityUnchanged = new(true, "Unchanged", null);

    private static readonly GoLiveStepResult Live = new(true, "Live", null);

    private static readonly GoLiveStepResult NotEnabled = new(
        false, "Not enabled", "honua-server did not list this protocol as enabled after the update.");

    private static readonly GoLiveStepResult TurnedOff = new(true, "Turned off", "This service no longer serves it.");

    private static readonly GoLiveStepResult StillEnabled = new(
        false, "Still enabled", "honua-server still lists this protocol as enabled after the update.");

    private static readonly GoLiveStepResult LayerEnabled = new(true, "Enabled", null);

    // Go live changes only the service's protocols and access; a disabled layer stays unqueryable until it
    // is enabled on the service settings page, so it is reported instead of claimed as live.
    private static readonly GoLiveStepResult LayerDisabled = new(
        false,
        "Disabled",
        "This layer is disabled on honua-server, so it does not serve. Enable it in the service settings.");

    private async Task<ServiceConfigurationResult> ApplyProtocolsAsync(GoLiveIntent intent, CancellationToken cancellationToken)
    {
        if (!intent.ChangesProtocols)
        {
            return new ServiceConfigurationResult
            {
                Succeeded = true,
                State = "Unchanged",
                EnabledProtocols = intent.ReviewedSettings.EnabledProtocols,
            };
        }

        return await serviceConfiguration.UpdateProtocolsAsync(
            new ServiceProtocolsCommand
            {
                ServiceName = intent.ServiceName,
                EnabledProtocols = intent.Plans.Select(plan => plan.ProtocolId).ToArray(),
            },
            cancellationToken).ConfigureAwait(false);
    }

    private static GoLiveProtocolResult[] ResultsFor(
        IReadOnlyList<PublishProtocolPlan> plans,
        ServiceConfigurationResult updated,
        Func<bool, GoLiveStepResult> whenEnabled) =>
        plans.Select(plan => new GoLiveProtocolResult(
            plan,
            updated.Succeeded
                ? whenEnabled(updated.EnabledProtocols.Contains(plan.ProtocolId, StringComparer.Ordinal))
                : ToStepResult(updated))).ToArray();

    private async Task<GoLiveStepResult> ApplyVisibilityAsync(GoLiveIntent intent, CancellationToken cancellationToken)
    {
        if (intent.Visibility is not { } visibility)
        {
            return VisibilityUnchanged;
        }

        var updated = await serviceConfiguration
            .UpdateAccessPolicyAsync(AccessPolicyFor(intent.ServiceName, visibility), cancellationToken)
            .ConfigureAwait(false);
        return ToStepResult(updated);
    }

    // Public keeps the role list: anonymous reads ignore it, but honua-server still applies it to writes.
    private static ServiceAccessPolicyCommand AccessPolicyFor(string serviceName, PublishVisibility visibility) =>
        new()
        {
            ServiceName = serviceName,
            AllowAnonymous = visibility == PublishVisibility.Public,
            AllowedRoles = visibility switch
            {
                PublishVisibility.Public => null,
                PublishVisibility.Private => [AdminRole],
                _ => [],
            },
        };

    private static GoLiveStepResult ToStepResult(ServiceConfigurationResult result) =>
        new(result.Succeeded, result.State, result.Detail);
}
