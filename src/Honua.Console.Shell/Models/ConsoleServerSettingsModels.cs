using System.Text.Json.Serialization;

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
    public bool Unreadable => string.Equals(Source, "unreadable", StringComparison.Ordinal);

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

// A null field keeps the stored value; an empty basemap URL or token removes it, and
// ResetDefaultMaxRecordCount returns the record count to the server's configured maximum.
public sealed record ConsoleServerSettingsUpdate
{
    public bool? PublicCatalogEnabled { get; init; }
    public int? DefaultMaxRecordCount { get; init; }
    public bool? ResetDefaultMaxRecordCount { get; init; }
    public string? DefaultBasemapUrl { get; init; }
    public string? BasemapToken { get; init; }

    [JsonIgnore]
    public bool HasChanges =>
        PublicCatalogEnabled is not null
        || DefaultMaxRecordCount is not null
        || ResetDefaultMaxRecordCount is true
        || DefaultBasemapUrl is not null
        || BasemapToken is not null;
}

public sealed record ConsoleServerSettingsSaveResult
{
    public bool Succeeded { get; init; }
    public bool Unsupported { get; init; }
    public string State { get; init; } = string.Empty;
    public string Detail { get; init; } = string.Empty;
    public ConsoleServerSettings? Settings { get; init; }
}
