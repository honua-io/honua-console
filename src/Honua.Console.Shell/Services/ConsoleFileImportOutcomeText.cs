using System.Globalization;
using Honua.Console.Contracts;

namespace Honua.Console.Shell.Services;

// Words a successful import by what it did to its table, as the server's target change reports it.
public static class ConsoleFileImportOutcomeText
{
    private const string PublishHint = "Publish it to make it a live layer.";

    public static string Describe(long featureCount, HonuaAdminImportTargetChange? change)
    {
        var features = Count(featureCount, "feature");
        if (change is null) return $"Imported {features}. {PublishHint}";
        if (!change.TargetExisted) return $"Created a new table with {features}. {PublishHint}";
        return Mode(change) switch
        {
            HonuaAdminImportLoadMode.Append =>
                $"Added {features} to the existing table. It had {Count(change.RowsBefore, "row")} and now has {Count(change.RowsAfter, "row")}.",
            HonuaAdminImportLoadMode.Replace =>
                $"Replaced the table's {Count(change.RowsBefore, "row")} with {features}.",
            _ => $"Imported {features}. {PublishHint}"
        };
    }

    private static HonuaAdminImportLoadMode? Mode(HonuaAdminImportTargetChange change) =>
        Enum.TryParse<HonuaAdminImportLoadMode>(change.LoadMode, ignoreCase: true, out var mode) ? mode : null;

    private static string Count(long value, string noun) =>
        $"{value.ToString("N0", CultureInfo.InvariantCulture)} {noun}{(value == 1 ? string.Empty : "s")}";
}
