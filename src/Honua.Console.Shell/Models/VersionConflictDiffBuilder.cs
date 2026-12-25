using System.Text.Json;
using Honua.Console.Contracts;

namespace Honua.Console.Shell.Models;

public enum ConflictSideState
{
    Present,
    Absent,
    NotSent,
}

public sealed record ConflictSides(ConflictSideState Base, ConflictSideState Default, ConflictSideState Version)
{
    public static readonly ConflictSides AllPresent = new(ConflictSideState.Present, ConflictSideState.Present, ConflictSideState.Present);
}

public static class VersionConflictDiffBuilder
{
    public static VersionConflictView Build(HonuaVersionConflict conflict)
    {
        ArgumentNullException.ThrowIfNull(conflict);

        var sides = new ConflictSides(
            StateOf(conflict, new(conflict.BaseAttributes, conflict.BaseGeometry, TypeOfAbsence: "duplicateInsert")),
            StateOf(conflict, new(conflict.DefaultAttributes, conflict.DefaultGeometry, TypeOfAbsence: "updateDelete")),
            StateOf(conflict, new(conflict.VersionAttributes, conflict.VersionGeometry, TypeOfAbsence: "deleteUpdate")));
        return new VersionConflictView
        {
            LayerId = conflict.LayerId,
            ObjectId = conflict.ObjectId,
            ConflictType = conflict.ConflictType,
            BaseGeometry = conflict.BaseGeometry,
            DefaultGeometry = conflict.DefaultGeometry,
            VersionGeometry = conflict.VersionGeometry,
            GeometryChanged = IsChanged(sides, conflict.BaseGeometry, (conflict.DefaultGeometry, conflict.VersionGeometry)),
            Sides = sides,
            FieldDiffs = conflict.FieldDiffs.Count > 0
                ? conflict.FieldDiffs.Select(diff => Row(sides, diff.Name, (diff.Base, diff.Default, diff.Version))).ToArray()
                : CompareImages(conflict, sides).Where(row => row.Changed || sides != ConflictSides.AllPresent).ToArray()
        };
    }

    public static IReadOnlyList<VersionConflictView> Build(IEnumerable<HonuaVersionConflict> conflicts)
    {
        ArgumentNullException.ThrowIfNull(conflicts);
        return conflicts.Select(Build).ToArray();
    }

    private sealed record SentSide(string? Attributes, string? Geometry, string TypeOfAbsence);

    // A type can name a side without the record although the server sent one, and the server can withhold a side
    // that has the record. A field comparison is only sent together with all three sides.
    private static ConflictSideState StateOf(HonuaVersionConflict conflict, SentSide side)
    {
        if (side.Attributes is not null || side.Geometry is not null || conflict.FieldDiffs.Count > 0) return ConflictSideState.Present;
        return string.Equals(conflict.ConflictType, side.TypeOfAbsence, StringComparison.OrdinalIgnoreCase)
            ? ConflictSideState.Absent
            : ConflictSideState.NotSent;
    }

    // The server lists no field differences when a side has no record, only the attributes of each side.
    private static IEnumerable<VersionFieldDiffView> CompareImages(HonuaVersionConflict conflict, ConflictSides sides)
    {
        var baseValues = ReadAttributes(conflict.BaseAttributes);
        var defaultValues = ReadAttributes(conflict.DefaultAttributes);
        var versionValues = ReadAttributes(conflict.VersionAttributes);
        return baseValues.Keys
            .Union(defaultValues.Keys)
            .Union(versionValues.Keys)
            .Select(name => Row(sides, name, (baseValues.GetValueOrDefault(name), defaultValues.GetValueOrDefault(name), versionValues.GetValueOrDefault(name))));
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

    private static VersionFieldDiffView Row(ConflictSides sides, string name, (string? Base, string? Default, string? Version) values) => new()
    {
        Name = name,
        Base = values.Base,
        Default = values.Default,
        Version = values.Version,
        Changed = IsChanged(sides, values.Base, (values.Default, values.Version))
    };

    // Changed when the sides that were sent do not all have the same JSON or WKT text.
    private static bool IsChanged(ConflictSides sides, string? baseValue, (string? Default, string? Version) edited) =>
        new[] { (State: sides.Base, Value: baseValue), (State: sides.Default, Value: edited.Default), (State: sides.Version, Value: edited.Version) }
            .Where(side => side.State != ConflictSideState.NotSent)
            .Select(side => side.Value)
            .Distinct(StringComparer.Ordinal)
            .Count() > 1;
}
