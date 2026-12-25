using System.Text.Json;
using Honua.Console.Contracts;

namespace Honua.Console.Shell.Models;

// The sides of a conflict that have the record.
[Flags]
public enum ConflictSides
{
    None = 0,
    Base = 1,
    Default = 2,
    Version = 4,
    All = Base | Default | Version
}

public static class VersionConflictDiffBuilder
{
    public static VersionConflictView Build(HonuaVersionConflict conflict)
    {
        ArgumentNullException.ThrowIfNull(conflict);

        var sidesWithRecord = FindSidesWithRecord(conflict.ConflictType);
        return new VersionConflictView
        {
            LayerId = conflict.LayerId,
            ObjectId = conflict.ObjectId,
            ConflictType = conflict.ConflictType,
            BaseGeometry = conflict.BaseGeometry,
            DefaultGeometry = conflict.DefaultGeometry,
            VersionGeometry = conflict.VersionGeometry,
            GeometryChanged = IsChanged(conflict.BaseGeometry, conflict.DefaultGeometry, conflict.VersionGeometry),
            SidesWithRecord = sidesWithRecord,
            FieldDiffs = conflict.FieldDiffs.Count > 0
                ? conflict.FieldDiffs.Select(diff => Row(diff.Name, diff.Base, (diff.Default, diff.Version))).ToArray()
                : CompareImages(conflict).Where(row => row.Changed || sidesWithRecord != ConflictSides.All).ToArray()
        };
    }

    public static IReadOnlyList<VersionConflictView> Build(IEnumerable<HonuaVersionConflict> conflicts)
    {
        ArgumentNullException.ThrowIfNull(conflicts);
        return conflicts.Select(Build).ToArray();
    }

    private static ConflictSides FindSidesWithRecord(string conflictType) => conflictType.ToLowerInvariant() switch
    {
        "updatedelete" => ConflictSides.Base | ConflictSides.Version,
        "deleteupdate" => ConflictSides.Base | ConflictSides.Default,
        "duplicateinsert" => ConflictSides.Default | ConflictSides.Version,
        _ => ConflictSides.All
    };

    // The server lists no field differences when a side has no record, only the attributes of each side.
    private static IEnumerable<VersionFieldDiffView> CompareImages(HonuaVersionConflict conflict)
    {
        var baseValues = ReadAttributes(conflict.BaseAttributes);
        var defaultValues = ReadAttributes(conflict.DefaultAttributes);
        var versionValues = ReadAttributes(conflict.VersionAttributes);
        return baseValues.Keys
            .Union(defaultValues.Keys)
            .Union(versionValues.Keys)
            .Select(name => Row(name, baseValues.GetValueOrDefault(name), (defaultValues.GetValueOrDefault(name), versionValues.GetValueOrDefault(name))));
    }

    private static Dictionary<string, string?> ReadAttributes(string? json)
    {
        var values = new Dictionary<string, string?>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(json)) return values;
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object) return values;
            foreach (var attribute in document.RootElement.EnumerateObject())
            {
                values[attribute.Name] = attribute.Value.ValueKind switch
                {
                    JsonValueKind.Null => null,
                    JsonValueKind.String => attribute.Value.GetString(),
                    _ => attribute.Value.GetRawText()
                };
            }
        }
        catch (JsonException)
        {
            values["attributes"] = json;
        }

        return values;
    }

    private static VersionFieldDiffView Row(string name, string? baseValue, (string? Default, string? Version) edited) => new()
    {
        Name = name,
        Base = baseValue,
        Default = edited.Default,
        Version = edited.Version,
        Changed = IsChanged(baseValue, edited.Default, edited.Version)
    };

    // A value triple is "changed" when the three images are not all equal (an ordinal compare of the JSON/WKT
    // text images), i.e. DEFAULT or version diverged from base. Used to highlight only the differing rows.
    private static bool IsChanged(string? baseValue, string? defaultValue, string? versionValue) =>
        !(string.Equals(baseValue, defaultValue, StringComparison.Ordinal)
          && string.Equals(baseValue, versionValue, StringComparison.Ordinal));
}
