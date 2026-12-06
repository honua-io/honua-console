namespace Honua.Console.Shell.Services;

// Server authentication and authorization do not depend on this mode.
public sealed record ConsolePresentation
{
    public string Mode { get; }
    public bool IsWitness => Mode == "witness";

    public ConsolePresentation(string? mode = null)
    {
        Mode = string.IsNullOrWhiteSpace(mode) ? "full" : mode.Trim().ToLowerInvariant();
        if (Mode is not ("full" or "witness"))
        {
            throw new ArgumentException("Honua:Console:Mode must be full or witness.", nameof(mode));
        }
    }
}
