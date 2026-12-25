namespace Honua.Console.Shell.Models;

// The states that the open panels read, so that a list beside a panel does not show an earlier state of the same operation.
public sealed class DeployOperationReads
{
    private readonly Dictionary<string, DeployOperationProposal> _reads = new(StringComparer.Ordinal);

    public void Record(DeployOperationProposal? read)
    {
        if (read is not null) _reads[read.OperationId] = read;
    }

    public DeployOperationProposal Latest(DeployOperationProposal listed) =>
        _reads.TryGetValue(listed.OperationId, out var read) && read.UpdatedAt >= listed.UpdatedAt ? read : listed;
}

public static class DeployOperationOrder
{
    public static IEnumerable<DeployOperationProposal> InListOrder(this IEnumerable<DeployOperationProposal> operations) =>
        operations.OrderByDescending(p => p.IsAwaitingApproval).ThenByDescending(p => p.UpdatedAt);
}
