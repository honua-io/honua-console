namespace Honua.Console.Shell.Models;

public sealed record ConsoleCorsPolicy
{
    public bool Bound { get; init; }
    public bool Supported { get; init; }
    public string Detail { get; init; } = string.Empty;
    public IReadOnlyList<string> AllowedOrigins { get; init; } = [];
    public bool AllowCredentials { get; init; }
    public int PreflightMaxAgeMinutes { get; init; } = 10;
    public string Source { get; init; } = "configuration";
    public DateTimeOffset? UpdatedAt { get; init; }
    public string? UpdatedBy { get; init; }

    public static ConsoleCorsPolicy Unbound(string detail) => new()
    {
        Bound = false,
        Supported = false,
        Detail = detail
    };

    public static ConsoleCorsPolicy Unavailable(string detail) => new()
    {
        Bound = false,
        Supported = true,
        Detail = detail
    };
}

public sealed record ConsoleCorsPolicyUpdate
{
    public IReadOnlyList<string> AllowedOrigins { get; init; } = [];
    public bool? AllowCredentials { get; init; }
    public int? PreflightMaxAgeMinutes { get; init; }
}

public sealed record ConsoleCorsPolicySaveResult
{
    public bool Succeeded { get; init; }
    public bool Unsupported { get; init; }
    public string State { get; init; } = string.Empty;
    public string Detail { get; init; } = string.Empty;
    public ConsoleCorsPolicy? Policy { get; init; }
}
