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

        var protocols = await EnableProtocolsAsync(intent.ServiceName, intent.Plans, cancellationToken)
            .ConfigureAwait(false);
        var visibility = await ApplyVisibilityAsync(intent, cancellationToken).ConfigureAwait(false);
        var outcome = new GoLiveOutcome(protocols, visibility, intent.LayerEnabled ? LayerEnabled : LayerDisabled);
        var updated = await serviceConfiguration.GetSettingsAsync(intent.ServiceName, cancellationToken)
            .ConfigureAwait(false);
        return new GoLiveAttempt(updated, outcome);
    }

    private static readonly GoLiveStepResult VisibilityUnchanged = new(true, "Unchanged", null);

    private static readonly GoLiveStepResult LayerEnabled = new(true, "Enabled", null);

    // Go live changes only the service's protocols and access; a disabled layer stays unqueryable until it
    // is enabled on the service settings page, so it is reported instead of claimed as live.
    private static readonly GoLiveStepResult LayerDisabled = new(
        false,
        "Disabled",
        "This layer is disabled on honua-server, so it does not serve. Enable it in the service settings.");

    private async Task<IReadOnlyList<GoLiveProtocolResult>> EnableProtocolsAsync(
        string serviceName,
        IReadOnlyList<PublishProtocolPlan> plans,
        CancellationToken cancellationToken)
    {
        var updated = await serviceConfiguration.UpdateProtocolsAsync(
            new ServiceProtocolsCommand
            {
                ServiceName = serviceName,
                EnabledProtocols = plans.Select(plan => plan.ProtocolId).ToArray(),
            },
            cancellationToken).ConfigureAwait(false);
        return plans.Select(plan => new GoLiveProtocolResult(plan, ProtocolResult(plan, updated))).ToArray();
    }

    private static GoLiveStepResult ProtocolResult(PublishProtocolPlan plan, ServiceConfigurationResult updated)
    {
        if (!updated.Succeeded)
        {
            return ToStepResult(updated);
        }

        return updated.EnabledProtocols.Contains(plan.ProtocolId, StringComparer.Ordinal)
            ? new GoLiveStepResult(true, "Live", null)
            : new GoLiveStepResult(false, "Not enabled", "honua-server did not list this protocol as enabled after the update.");
    }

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

    // Public keeps the role list: it no longer limits reads, but honua-server still applies it to writes.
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
