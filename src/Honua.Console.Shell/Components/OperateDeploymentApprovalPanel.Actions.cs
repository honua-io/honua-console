using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.Shell.Components;

public partial class OperateDeploymentApprovalPanel
{
    // Everything the confirmation shows, taken when it opens, so that a later read cannot change what is confirmed.
    private sealed record RollbackRequest(DeployOperationProposal Operation, string? Reason)
    {
        public string OperationId => Operation.OperationId;

        public string Service => Operation.Service;

        public string Environment => Operation.Environment;

        public string Revision => Operation.DesiredRevision;

        public bool HasPlan => Operation.RollbackPlan is not null;

        public bool IsDataAffecting => Operation.RollbackPlan is { IsDataAffecting: true };
    }

    private void RequestRollback()
    {
        if (ActionsOff || _proposal is not { IsRollbackEligible: true } operation)
        {
            return;
        }

        ForgetAnswer();
        _closedConfirmation = null;
        _rollbackRequest = new RollbackRequest(operation, string.IsNullOrWhiteSpace(_reason) ? null : _reason.Trim());
    }

    private void CancelRollback() => _rollbackRequest = null;

    private async Task ConfirmRollbackAsync()
    {
        if (ActionsOff || _rollbackRequest is not { } request)
        {
            return;
        }

        _rollbackRequest = null;
        await RunActionAsync(DeployAction.Rollback, limit => ApprovalClient.RollbackAsync(request.OperationId, request.Reason, limit));
    }

    private async Task RunActionAsync(
        DeployAction action,
        Func<CancellationToken, Task<OperateSectionResult<DeployOperationProposal>>> send)
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        _reviewGeneration++;
        _answer = null;
        _closedConfirmation = null;
        var generation = _operationGeneration;
        try
        {
            await OnRequestSent.InvokeAsync(OperationId);
            var result = OfThisOperation(await TimeLimited.ChangeAsync(send, AnswerLimit));
            if (!IsCurrentOperation(generation)) return;
            if (result is { IsAllowed: true, Value: { } returned })
            {
                Apply(result);
                _answer = DeployActionAnswer.Answered(action);
                if (DeployActionOutcome.Of(_answer, returned.Lifecycle).IsTakenUp) _reason = null;
                await ReportStateAsync(result);
                if (!IsCurrentOperation(generation)) return;
                await OnActioned.InvokeAsync(returned);
            }
            else
            {
                await ShowRefusalAsync(Refusal(action, result), generation);
            }
        }
        finally
        {
            if (IsCurrentOperation(generation)) _busy = false;
        }
    }

    private OperateSectionResult<DeployOperationProposal> OfThisOperation(OperateSectionResult<DeployOperationProposal> result) =>
        result is { IsAllowed: true, Value: { } returned } && !string.Equals(returned.OperationId, OperationId, StringComparison.Ordinal)
            ? OperateSectionResult<DeployOperationProposal>.Denied(OperateSectionStatus.Unavailable, UnansweredRequest.Message)
            : result;

    // A refused or unanswered request may still have changed the operation, so its state is read again before anything else is offered.
    private async Task ShowRefusalAsync(DeployActionAnswer refusal, int generation)
    {
        var before = _proposal?.Lifecycle;
        _answer = refusal;
        StateHasChanged();
        var current = await ReadOperationAsync();
        if (!IsCurrentOperation(generation)) return;
        Apply(current);
        _answer = refusal;
        await ReportStateAsync(current);
        if (!IsCurrentOperation(generation)) return;
        if (refusal.Kind == DeployAnswerKind.Unanswered && current is { IsAllowed: true, Value: { } changed } && changed.Lifecycle != before)
        {
            await OnActioned.InvokeAsync(changed);
        }
    }

    private static DeployActionAnswer Refusal<T>(DeployAction action, OperateSectionResult<T> refusal)
    {
        var message = string.IsNullOrWhiteSpace(refusal.Message)
            ? OperateSectionPresentation.FallbackMessage(refusal.Status)
            : refusal.Message;
        return new(action, UnansweredRequest.IsReportedBy(message) ? DeployAnswerKind.Unanswered : DeployAnswerKind.Refused, message);
    }

    private async Task ReadAgainAsync()
    {
        if (_busy) return;
        _busy = true;
        _reviewGeneration++;
        var generation = _operationGeneration;
        try
        {
            await LoadAsync();
        }
        finally
        {
            if (IsCurrentOperation(generation)) _busy = false;
        }
    }
}
