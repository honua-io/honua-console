using System.Globalization;
using Honua.Console.Contracts;

namespace Honua.Console.Shell.Pages;

public partial class StudioWorkflowEditorPage
{
    private static string DescribeRetries(StepRetryPolicy? policy)
    {
        if (policy is null)
        {
            return "no retry settings";
        }

        var attempts = policy.MaxAttempts == 1 ? "1 attempt" : $"{policy.MaxAttempts} attempts";
        var multiplier = policy.BackoffMultiplier.ToString(CultureInfo.InvariantCulture);
        return $"{attempts}, first retry after {policy.InitialDelaySeconds} s, then {multiplier} times the last delay, at most {policy.MaxDelaySeconds} s";
    }

    private string? DescribeRaisedDelay()
    {
        var before = _draft!.StoredRetryPolicy?.MaxDelaySeconds;
        var now = _draft.RetryPolicyForNewStep()?.MaxDelaySeconds;
        return now > before
            ? $"The longest delay between attempts was {before} s. It is raised to {now} s to allow this backoff."
            : null;
    }

    private void OnRetryEdit()
    {
        _draft?.ApplyRetryToAllNodes();
        OnEdit();
    }

    private void RemoveRetrySettings()
    {
        _draft!.RemoveRetrySettings();
        OnEdit();
    }
}
