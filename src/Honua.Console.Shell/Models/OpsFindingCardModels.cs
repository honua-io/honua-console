namespace Honua.Console.Shell.Models;

public sealed record OpsFindingProposeOutcome(
    bool IsError,
    bool IsProposed,
    bool IsCompleted,
    string? ProposalId,
    string OutcomeStatus,
    string Message);

public sealed record OpsFindingAutonomyBadge(
    string State,
    string Label,
    OperateStatus Status);
