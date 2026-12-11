namespace Honua.Console.Shell.Models;

public sealed record ConsoleServerSettings
{
    public bool Bound { get; init; }
    public bool Supported { get; init; }
    public string Detail { get; init; } = string.Empty;
    public bool PublicCatalogEnabled { get; init; } = true;
    public int DefaultMaxRecordCount { get; init; }
    public int MaxRecordCountLimit { get; init; }
    public string? DefaultBasemapUrl { get; init; }
    public bool BasemapTokenConfigured { get; init; }
    public string Source { get; init; } = "configuration";
    public DateTimeOffset? UpdatedAt { get; init; }
    public string? UpdatedBy { get; init; }

    public static ConsoleServerSettings Unbound(string detail) => new()
    {
        Bound = false,
        Supported = false,
        Detail = detail
    };

    public static ConsoleServerSettings Unavailable(string detail) => new()
    {
        Bound = false,
        Supported = true,
        Detail = detail
    };
}

// A null field keeps the stored value; an empty basemap URL or token removes it.
public sealed record ConsoleServerSettingsUpdate
{
    public bool? PublicCatalogEnabled { get; init; }
    public int? DefaultMaxRecordCount { get; init; }
    public string? DefaultBasemapUrl { get; init; }
    public string? BasemapToken { get; init; }
}

public sealed record ConsoleServerSettingsSaveResult
{
    public bool Succeeded { get; init; }
    public bool Unsupported { get; init; }
    public string State { get; init; } = string.Empty;
    public string Detail { get; init; } = string.Empty;
    public ConsoleServerSettings? Settings { get; init; }
}
