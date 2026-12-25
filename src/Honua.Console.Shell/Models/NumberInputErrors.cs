namespace Honua.Console.Shell.Models;

public sealed record NumberInputErrors(IReadOnlyCollection<string> InputNames, Action Dismiss);
