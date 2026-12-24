namespace Honua.Console.Shell.Models;

public sealed record ProposalAccessValue(string Path, string Value);

public sealed record ProposalAccessValues(IReadOnlyList<ProposalAccessValue> Values)
{
    // False when there were more values than the review lists, or some could not be read.
    public bool IsComplete { get; init; }
}
