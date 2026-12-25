using Honua.Console.Shell.Services;

namespace Honua.Console.Shell.Models;

// What a page shows for something that it reads more than once: a failed read does not replace what was read before it.
public sealed record LastRead<T>(OperateSectionResult<T> Result)
{
    public bool IsStale { get; init; }

    public static LastRead<T> Next(LastRead<T>? previous, OperateSectionResult<T> read) =>
        read.IsAllowed || previous is not { Result.IsAllowed: true }
            ? new(read)
            : previous with { IsStale = true };
}
