using System.Globalization;

namespace Honua.Console.Shell.Services;

public static class ConsoleTimestampFormatter
{
    public static string FormatDateTime(DateTimeOffset value, TimeZoneInfo? timeZone = null) =>
        Format(value, "yyyy-MM-dd HH:mm", timeZone);

    public static string FormatDateTime(DateTime value, TimeZoneInfo? timeZone = null) =>
        Format(ToUtcOffset(value), "yyyy-MM-dd HH:mm", timeZone);

    public static string FormatDateTimeWithSeconds(DateTimeOffset value, TimeZoneInfo? timeZone = null) =>
        Format(value, "yyyy-MM-dd HH:mm:ss", timeZone);

    public static string FormatDateTimeWithSeconds(DateTime value, TimeZoneInfo? timeZone = null) =>
        Format(ToUtcOffset(value), "yyyy-MM-dd HH:mm:ss", timeZone);

    public static string FormatTime(DateTimeOffset value, TimeZoneInfo? timeZone = null) =>
        Format(value, "HH:mm:ss", timeZone);

    public static string FormatTime(DateTime value, TimeZoneInfo? timeZone = null) =>
        Format(ToUtcOffset(value), "HH:mm:ss", timeZone);

    // The Unix epoch marks a date the server did not state.
    public static string FormatKnownDate(DateTimeOffset value) =>
        value > DateTimeOffset.UnixEpoch
            ? value.ToLocalTime().ToString("MMM d, yyyy", CultureInfo.InvariantCulture)
            : "—";

    public static string LocalTimeZoneLabel(DateTimeOffset reference, TimeZoneInfo? timeZone = null)
    {
        var tz = timeZone ?? TimeZoneInfo.Local;
        var local = TimeZoneInfo.ConvertTime(reference, tz);
        return ResolveZoneLabel(tz, local);
    }

    private static string Format(DateTimeOffset value, string pattern, TimeZoneInfo? timeZone)
    {
        var tz = timeZone ?? TimeZoneInfo.Local;
        var local = TimeZoneInfo.ConvertTime(value, tz);
        var zone = ResolveZoneLabel(tz, local);
        return $"{local.ToString(pattern, CultureInfo.InvariantCulture)} {zone}";
    }

    private static DateTimeOffset ToUtcOffset(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => new DateTimeOffset(value, TimeSpan.Zero),
        DateTimeKind.Local => new DateTimeOffset(value),
        _ => new DateTimeOffset(DateTime.SpecifyKind(value, DateTimeKind.Utc), TimeSpan.Zero),
    };

    private static string ResolveZoneLabel(TimeZoneInfo tz, DateTimeOffset local)
    {
        if (IsUtcZone(tz, local.Offset))
        {
            return "UTC";
        }

        var name = tz.IsDaylightSavingTime(local) ? tz.DaylightName : tz.StandardName;
        return TryAbbreviateZoneName(name) ?? FormatUtcOffset(local.Offset);
    }

    private static bool IsUtcZone(TimeZoneInfo tz, TimeSpan offset) =>
        offset == TimeSpan.Zero &&
        (string.Equals(tz.Id, "UTC", StringComparison.OrdinalIgnoreCase) ||
         string.Equals(tz.Id, "Etc/UTC", StringComparison.OrdinalIgnoreCase) ||
         string.Equals(tz.Id, "Coordinated Universal Time", StringComparison.OrdinalIgnoreCase));

    private static string? TryAbbreviateZoneName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var trimmed = name.Trim();
        if (trimmed.Length is >= 2 and <= 5 && trimmed.All(char.IsLetter))
        {
            return trimmed.ToUpperInvariant();
        }

        if (!trimmed.Contains(' ') ||
            trimmed.StartsWith("GMT", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("UTC", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var letters = new List<char>(6);
        foreach (var part in trimmed.Split([' ', '-'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (char.IsLetter(part[0]))
            {
                letters.Add(char.ToUpperInvariant(part[0]));
            }
        }

        return letters.Count is >= 2 and <= 5 ? new string([.. letters]) : null;
    }

    private static string FormatUtcOffset(TimeSpan offset)
    {
        if (offset == TimeSpan.Zero)
        {
            return "UTC";
        }

        var sign = offset < TimeSpan.Zero ? "-" : "+";
        var abs = offset.Duration();
        return abs.Minutes == 0
            ? $"UTC{sign}{abs.Hours}"
            : $"UTC{sign}{abs.Hours:00}:{abs.Minutes:00}";
    }
}
