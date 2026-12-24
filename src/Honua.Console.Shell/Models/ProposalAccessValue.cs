namespace Honua.Console.Shell.Models;

public sealed record ProposalAccessValue(string Path, string Value);

public enum ProposalAccessCoverage
{
    Listed,
    Partial,
    ArgumentsWithheld,
}

public sealed record ProposalAccessValues(IReadOnlyList<ProposalAccessValue> Values, ProposalAccessCoverage Coverage);
