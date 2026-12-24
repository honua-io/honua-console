namespace Honua.Console.Shell.Models;

public sealed record ProposalAccessValue(string Path, string Value);

// IsComplete is false when there were more values than the review lists, or some could not be read.
public sealed record ProposalAccessValues(IReadOnlyList<ProposalAccessValue> Values, bool IsComplete);
