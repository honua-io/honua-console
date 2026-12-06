namespace Honua.Console.Shell.Models;

public sealed record OpsFindingProposeOutcome
{
    public bool IsError { get; init; }

    public bool IsProposed { get; init; }

    public bool IsCompleted { get; init; }

    public string? ProposalId { get; init; }

    public required string OutcomeStatus { get; init; }

    public required string Message { get; init; }
}

public sealed record OpsFindingAutonomyBadge(
    string State,
    string Label,
    OperateStatus Status);
