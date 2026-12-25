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
        await RunActionAsync(DeployAction.Rollback, () => ApprovalClient.RollbackAsync(request.OperationId, request.Reason));
    }

    private async Task RunActionAsync(
        DeployAction action,
        Func<Task<OperateSectionResult<DeployOperationProposal>>> send)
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
            var result = await send();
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

    // A refused or unanswered request may still have changed the operation, so its state is read again before anything else is offered.
    private async Task ShowRefusalAsync(DeployActionAnswer refusal, int generation)
    {
        _answer = refusal;
        StateHasChanged();
        var current = await ApprovalClient.GetOperationAsync(OperationId);
        if (!IsCurrentOperation(generation)) return;
        Apply(current);
        _answer = refusal;
        await ReportStateAsync(current);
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
