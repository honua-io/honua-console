using Honua.Console.Contracts;
using Honua.Console.Shell.Services;

namespace Honua.Console.Shell.Models;

// The recovery that was requested for one operation, and the server's answer once there is one.
public sealed record DeployRecoveryRequest(string OperationId, OperateSectionResult<OpsFindingProposeResponse>? Answer = null)
{
    public bool IsWaiting => Answer is null;

    public bool IsProposalCreated => Answer?.Value is { Status: "ProposalCreated", ProposalId.Length: > 0 };

    public bool IsExecuted => Answer?.Value is { Status: "Executed", ExecutionOperationId.Length: > 0 };

    public bool IsRefused => !IsWaiting && !IsProposalCreated && !IsExecuted;

    public string RefusalMessage
    {
        get
        {
            if (Answer?.Status == OperateSectionStatus.Missing)
            {
                return "The server no longer has this finding, or the finding no longer has a recovery.";
            }

            var message = Answer is { IsAllowed: true } ? Answer.Value?.Message : Answer?.Message;
            if (!string.IsNullOrWhiteSpace(message)) return message;
            return Answer?.Value?.Status is { Length: > 0 } status
                ? $"The server reported the result \"{status}\"."
                : "The server reported neither a proposal nor a started operation.";
        }
    }
}
