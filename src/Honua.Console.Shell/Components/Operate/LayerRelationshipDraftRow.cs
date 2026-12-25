using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Components.Operate;

internal sealed record CatalogLayerChoice(int LayerId, string Name);

internal sealed class LayerRelationshipDraftRow
{
    // Tells the controls of one row from those of the others; a stored id can be blank or repeated.
    public string Key { get; } = Guid.NewGuid().ToString("N");
    public string? Id { get; init; }

    // Finds this row in a stored list.
    public required string StoredKey { get; init; }

    // Set when the last read list differs from what this page knew of the row.
    public string? ChangedElsewhere { get; set; }

    public string? Name { get; set; }
    public int? RelatedLayerId { get; set; }
    public string Role { get; set; } = "origin";
    public string Cardinality { get; set; } = "one-to-many";
    public string? OriginField { get; set; }
    public string? DestinationField { get; set; }
    public int? EsriRelationshipId { get; set; }
    public string? Description { get; set; }
    public bool? Composite { get; set; }

    public bool CustomRelatedLayerMode { get; set; }
    public bool CustomOriginFieldMode { get; set; }
    public bool CustomDestinationFieldMode { get; set; }

    public static IEnumerable<LayerRelationshipDraftRow> FromList(IEnumerable<ConsoleLayerRelationship> relationships) =>
        RelationshipListMerge.ByKey(relationships).Select(entry => From(entry.Key, entry.Value));

    public static LayerRelationshipDraftRow From(string storedKey, ConsoleLayerRelationship rel) => new()
    {
        StoredKey = storedKey,
        Id = rel.Id,
        Name = rel.Name,
        RelatedLayerId = rel.RelatedLayerId,
        Role = NormalizeRole(rel.Role),
        Cardinality = NormalizeCardinality(rel.Cardinality),
        OriginField = rel.OriginField,
        DestinationField = rel.DestinationField,
        EsriRelationshipId = rel.EsriRelationshipId,
        Description = rel.Description,
        Composite = rel.Composite,
    };

    public static LayerRelationshipDraftRow CreateNew(int? esriRelationshipId)
    {
        var id = NewRelationshipId();
        return new() { Id = id, StoredKey = RelationshipListMerge.KeyOf(id, 0), EsriRelationshipId = esriRelationshipId, Composite = false };
    }

    public static LayerRelationshipDraftRow FromForeignKey(ConsoleLayerForeignKeySuggestion fk, int? esriRelationshipId)
    {
        var row = CreateNew(esriRelationshipId);
        row.Name = !string.IsNullOrWhiteSpace(fk.SuggestedName) ? fk.SuggestedName : BuildDefaultName(fk);
        row.RelatedLayerId = fk.EffectiveRelatedLayerId;
        row.Role = NormalizeRole(fk.SuggestedRole);
        row.Cardinality = NormalizeCardinality(fk.SuggestedCardinality);
        row.OriginField = fk.OriginField;
        row.DestinationField = fk.DestinationField;
        return row;
    }

    public ConsoleLayerRelationship ToModel() => new()
    {
        Id = Id,
        Name = Name,
        RelatedLayerId = RelatedLayerId,
        Role = Role,
        Cardinality = Cardinality,
        OriginField = OriginField,
        DestinationField = DestinationField,
        EsriRelationshipId = EsriRelationshipId,
        Description = Description,
        Composite = Composite,
    };

    // An edited value stays if it differs from what this page read or sent before, or if the page did not know this row as stored.
    public void TakeOver(ConsoleLayerRelationship stored, IReadOnlyList<ConsoleLayerRelationship> known)
    {
        var own = ToModel();
        Name = Keep(row => row.Name);
        RelatedLayerId = Keep(row => row.RelatedLayerId);
        Role = NormalizeRole(Keep(row => row.Role));
        Cardinality = NormalizeCardinality(Keep(row => row.Cardinality));
        OriginField = Keep(row => row.OriginField);
        DestinationField = Keep(row => row.DestinationField);
        EsriRelationshipId = Keep(row => row.EsriRelationshipId);
        Description = stored.Description;
        Composite = stored.Composite;

        T Keep<T>(Func<ConsoleLayerRelationship, T> member) =>
            known.Count > 0 && known.All(version => Equals(member(version), member(own))) ? member(stored) : member(own);
    }

    public static int CountChanges(IReadOnlyList<LayerRelationshipDraftRow> rows, IEnumerable<ConsoleLayerRelationship> baseline)
    {
        var stored = RelationshipListMerge.ByKey(baseline);
        return rows.Sum(row => stored.Remove(row.StoredKey, out var original) ? CountRowDifferences(row.ToModel(), original) : 1) + stored.Count;
    }

    public static int NextFreeEsriId(IReadOnlyList<LayerRelationshipDraftRow> rows, IEnumerable<int> otherServiceIds)
    {
        var usedIds = rows
            .Where(row => row.EsriRelationshipId.HasValue)
            .Select(row => row.EsriRelationshipId!.Value)
            .Concat(otherServiceIds)
            .ToHashSet();
        return Enumerable.Range(0, usedIds.Count + 1).First(id => !usedIds.Contains(id));
    }

    public static string NormalizeRole(string? role) =>
        role?.Trim() is { } value
        && (string.Equals(value, "destination", StringComparison.OrdinalIgnoreCase)
            || string.Equals(value, "esriRelRoleDestination", StringComparison.OrdinalIgnoreCase))
            ? "destination"
            : "origin";

    public static string NormalizeCardinality(string? cardinality) =>
        cardinality?.ToLowerInvariant() switch
        {
            "one-to-one" => "one-to-one",
            "many-to-many" => "many-to-many",
            _ => "one-to-many",
        };

    public static string FormatForeignKeyTarget(ConsoleLayerForeignKeySuggestion fk)
    {
        var name = !string.IsNullOrWhiteSpace(fk.RelatedLayerName)
            ? fk.RelatedLayerName
            : !string.IsNullOrWhiteSpace(fk.RelatedTableName)
                ? (!string.IsNullOrWhiteSpace(fk.RelatedSchemaName)
                    ? $"{fk.RelatedSchemaName}.{fk.RelatedTableName}"
                    : fk.RelatedTableName)
                : "Related table";

        return fk.EffectiveRelatedLayerId is { } id
            ? $"{name} (#{id})"
            : $"{name} (unpublished table)";
    }

    private static int CountRowDifferences(ConsoleLayerRelationship row, ConsoleLayerRelationship original) =>
        (row.Name == original.Name ? 0 : 1)
        + (row.RelatedLayerId == original.RelatedLayerId ? 0 : 1)
        + (row.Role == original.Role ? 0 : 1)
        + (row.Cardinality == original.Cardinality ? 0 : 1)
        + (row.OriginField == original.OriginField ? 0 : 1)
        + (row.DestinationField == original.DestinationField ? 0 : 1)
        + (row.EsriRelationshipId == original.EsriRelationshipId ? 0 : 1);

    // The server takes the id from the caller and refuses a blank or repeated one.
    private static string NewRelationshipId() => $"rel-{Guid.NewGuid():N}";

    private static string BuildDefaultName(ConsoleLayerForeignKeySuggestion fk) =>
        (fk.RelatedLayerName ?? fk.RelatedTableName ?? "related").Trim().ToLowerInvariant().Replace(' ', '_');
}
