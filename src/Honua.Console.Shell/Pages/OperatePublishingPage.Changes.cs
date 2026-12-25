using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.Shell.Pages;

public partial class OperatePublishingPage
{
    private UnconfirmedPublicationChange? _unconfirmed;

    private bool ActionsOff => IsBusy || _unconfirmed is { NeedsRead: true };

    private sealed record PublicationChange(string SuccessMessage, string FailureMessage, Func<string, Task<PublishingLookupResult>> SendAsync)
    {
        public Action Confirmed { get; init; } = () => { };
    }

    private Task RepublishAsync()
    {
        var command = new PublishingRepublishCommand(
            Title: string.IsNullOrWhiteSpace(_republishTitle) ? null : _republishTitle.Trim());
        return ChangeAsync(new(
            "New version released.",
            "Couldn't release the new version",
            publicationId => PublishingData.RepublishAsync(publicationId, command))
        {
            Confirmed = () => _republishTitle = string.Empty
        });
    }

    private Task RollbackAsync(string targetVersionId) => ChangeAsync(new(
        "Previous version restored.",
        "Couldn't restore the previous version",
        publicationId => PublishingData.RollbackAsync(publicationId, new(TargetVersionId: targetVersionId))));

    private Task ChangeAsync(PublicationChange change)
    {
        if (_disposed || ActionsOff || _lookup is not { Review: { } review } before)
        {
            return Task.CompletedTask;
        }

        var generation = _lookupGeneration;
        return Notifications.RunGuardedAsync(
            async () =>
            {
                var answer = await change.SendAsync(review.ResourceId);
                AnnounceOutcome(answer, change, review.ResourceId);
                if (generation != _lookupGeneration) return;
                if (answer.HasReview) change.Confirmed();
                await ShowOutcomeAsync(before, answer);
            },
            setBusy: BusyFor(generation),
            failureMessage: change.FailureMessage);
    }

    private async Task ShowOutcomeAsync(PublishingLookupResult before, PublishingLookupResult answer)
    {
        _lookup = answer.HasReview ? answer : before with { CapabilityStates = answer.CapabilityStates };
        if (answer.HasReview)
        {
            _unconfirmed = null;
        }
        else if (answer.UnconfirmedReason is { } reason)
        {
            _unconfirmed = new(reason, before.LiveRevision);
            await ReadUnconfirmedAsync();
        }
    }

    private Task ReadAgainAsync() => Notifications.RunGuardedAsync(
        ReadUnconfirmedAsync,
        setBusy: BusyFor(_lookupGeneration),
        failureMessage: "Couldn't read the publication");

    private async Task ReadUnconfirmedAsync()
    {
        if (_disposed || _lookup is not { Review: { } review } before || _unconfirmed is not { } change)
        {
            return;
        }

        var generation = _lookupGeneration;
        _unconfirmed = change with { LiveRevision = null };
        try
        {
            var read = await PublishingData.LookupAsync(review.ResourceId, _lifetime.Token);
            if (generation != _lookupGeneration) return;
            _lookup = read.HasReview ? read : before with { CapabilityStates = read.CapabilityStates };
            _unconfirmed = change with { LiveRevision = read.HasReview ? read.LiveRevision : null };
        }
        catch (OperationCanceledException) when (_disposed) { }
    }

    private void AnnounceOutcome(PublishingLookupResult answer, PublicationChange change, string publicationId)
    {
        if (answer.HasReview)
        {
            Notifications.Success(change.SuccessMessage);
        }
        else if (answer.UnconfirmedReason is { } reason)
        {
            Notifications.Warning($"Not confirmed: the change of publication '{publicationId}' may be live. {reason}");
        }
        else
        {
            Notifications.Error($"{change.FailureMessage}. {ReasonOf(answer)}".TrimEnd());
        }
    }

    private static string ReasonOf(PublishingLookupResult answer) =>
        answer.CapabilityStates.FirstOrDefault()?.Detail ?? string.Empty;
}
