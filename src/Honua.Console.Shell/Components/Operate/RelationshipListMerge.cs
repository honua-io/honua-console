using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Components.Operate;

// What a newly read list changed against the lists this page read or sent before.
internal sealed record RelationshipListChange(IReadOnlyList<string> Removed, IReadOnlyList<string> RemovedHereButChanged);

internal static class RelationshipListMerge
{
    // Null when the stored list is one of the known lists. The rows are then the operator's own and stay as they are.
    // Otherwise the rows follow the stored list, except for the operator's edits.
    public static RelationshipListChange? TakeOver(
        List<LayerRelationshipDraftRow> rows,
        IReadOnlyList<ConsoleLayerRelationship[]> knownLists,
        ConsoleLayerRelationship[] stored)
    {
        foreach (var row in rows) row.ChangedElsewhere = null;
        var storedByKey = ByKey(stored);
        var known = knownLists.Select(ByKey).ToArray();
        if (known.Any(list => IsSame(list, storedByKey))) return null;

        var removed = RemoveRowsNoLongerStored(rows, known, storedByKey);
        var removedHere = TakeOverStoredRows(rows, known, storedByKey);
        return new(removed, removedHere);
    }

    // An id can be blank or repeated, so its position among equal ids is part of the key.
    public static Dictionary<string, ConsoleLayerRelationship> ByKey(IEnumerable<ConsoleLayerRelationship> relationships) =>
        relationships
            .GroupBy(relationship => relationship.Id ?? string.Empty, StringComparer.Ordinal)
            .SelectMany(group => group.Select((relationship, index) => (Key: KeyOf(group.Key, index), Relationship: relationship)))
            .ToDictionary(entry => entry.Key, entry => entry.Relationship, StringComparer.Ordinal);

    public static bool HasSameRows(IEnumerable<ConsoleLayerRelationship> first, IEnumerable<ConsoleLayerRelationship> second) =>
        ByKey(first).Keys.ToHashSet(StringComparer.Ordinal).SetEquals(ByKey(second).Keys);

    public static string KeyOf(string id, int index) => $"{index}:{id}";

    private static bool IsSame(Dictionary<string, ConsoleLayerRelationship> first, Dictionary<string, ConsoleLayerRelationship> second) =>
        first.Count == second.Count && first.All(entry => second.GetValueOrDefault(entry.Key) == entry.Value);

    private static string[] RemoveRowsNoLongerStored(
        List<LayerRelationshipDraftRow> rows,
        Dictionary<string, ConsoleLayerRelationship>[] known,
        Dictionary<string, ConsoleLayerRelationship> stored)
    {
        var gone = rows.Where(row => !stored.ContainsKey(row.StoredKey) && known.All(list => list.ContainsKey(row.StoredKey))).ToArray();
        var untouched = gone.Where(row => known.All(list => list[row.StoredKey] == row.ToModel())).ToArray();
        foreach (var row in gone) row.ChangedElsewhere = "No longer in the stored list. This edited row is part of the next save.";
        rows.RemoveAll(untouched.Contains);
        return [.. untouched.Select(row => NameOf(row.ToModel()))];
    }

    private static string[] TakeOverStoredRows(
        List<LayerRelationshipDraftRow> rows,
        Dictionary<string, ConsoleLayerRelationship>[] known,
        Dictionary<string, ConsoleLayerRelationship> stored)
    {
        var removedHere = new List<string>();
        foreach (var (key, relationship) in stored)
        {
            var knownVersions = known.Where(list => list.ContainsKey(key)).Select(list => list[key]).ToArray();
            var isUnchanged = knownVersions.Contains(relationship);
            var row = rows.FirstOrDefault(candidate => candidate.StoredKey == key);
            if (row is not null)
            {
                row.TakeOver(relationship, knownVersions);
                if (!isUnchanged) row.ChangedElsewhere = "Changed in the stored list.";
            }
            else if (knownVersions.Length == 0)
            {
                rows.Add(LayerRelationshipDraftRow.From(key, relationship));
                rows[^1].ChangedElsewhere = "New in the stored list.";
            }
            else if (!isUnchanged)
            {
                removedHere.Add(NameOf(relationship));
            }
        }

        return [.. removedHere];
    }

    private static string NameOf(ConsoleLayerRelationship relationship) =>
        string.IsNullOrWhiteSpace(relationship.Name) ? "(no name)" : relationship.Name;
}
