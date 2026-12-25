using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.Shell.Components;

public partial class OperateDeploymentApprovalPanel
{
    private ConsoleDeployApprovalReview? _review;
    private int _reviewGeneration;

    private bool ApproveOff => ActionsOff || _proposal is { BlockingReasons.Count: > 0 };

    private void CancelReview()
    {
        if (_busy) return;
        _review = null;
        _reviewGeneration++;
    }

    private async Task ApproveAsync()
    {
        if (ApproveOff) return;
        if (_review is { } review)
        {
            _review = null;
            await RunActionAsync(DeployAction.Approval, limit => ApprovalClient.SubmitAsync(review, _reason, limit));
            return;
        }

        _busy = true;
        ForgetAnswer();
        var generation = ++_reviewGeneration;
        var operationGeneration = _operationGeneration;
        try
        {
            var result = await TimeLimited.ReadAsync(limit => ApprovalClient.OpenSubmitReviewAsync(OperationId, limit), AnswerLimit);
            if (!IsCurrentOperation(operationGeneration) || generation != _reviewGeneration) return;
            if (result.IsAllowed && result.Value is { } opened)
            {
                _review = opened;
                await ApplyAsync(OperateSectionResult<DeployOperationProposal>.Allowed(opened.Operation));
            }
            else
            {
                _answer = Refusal(DeployAction.Approval, result);
            }
        }
        finally
        {
            if (IsCurrentOperation(operationGeneration)) _busy = false;
        }
    }
}
