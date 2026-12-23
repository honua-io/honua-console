using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Components.Operate;

internal sealed record CatalogLayerChoice(int LayerId, string Name);

internal sealed class LayerRelationshipDraftRow
{
    public string? Id { get; init; }
    public string? Name { get; set; }
    public int? RelatedLayerId { get; set; }
    public string Role { get; set; } = "origin";
    public string Cardinality { get; set; } = "one-to-many";
    public string? OriginField { get; set; }
    public string? DestinationField { get; set; }
    public int? EsriRelationshipId { get; set; }
    public string? Description { get; init; }
    public bool? Composite { get; init; }

    public bool CustomRelatedLayerMode { get; set; }
    public bool CustomOriginFieldMode { get; set; }
    public bool CustomDestinationFieldMode { get; set; }

    public static LayerRelationshipDraftRow From(ConsoleLayerRelationship rel) => new()
    {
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

    public static LayerRelationshipDraftRow CreateNew(int? esriRelationshipId) => new()
    {
        Id = NewRelationshipId(),
        EsriRelationshipId = esriRelationshipId,
    };

    public static LayerRelationshipDraftRow FromForeignKey(ConsoleLayerForeignKeySuggestion fk, int? esriRelationshipId) => new()
    {
        Id = NewRelationshipId(),
        Name = !string.IsNullOrWhiteSpace(fk.SuggestedName) ? fk.SuggestedName : BuildDefaultName(fk),
        RelatedLayerId = fk.EffectiveRelatedLayerId,
        Role = NormalizeRole(fk.SuggestedRole),
        Cardinality = NormalizeCardinality(fk.SuggestedCardinality),
        OriginField = fk.OriginField,
        DestinationField = fk.DestinationField,
        EsriRelationshipId = esriRelationshipId,
    };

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

    public static int CountChanges(IReadOnlyList<LayerRelationshipDraftRow> rows, ConsoleLayerRelationship[] baseline)
    {
        var current = rows.Select(row => row.ToModel()).ToArray();
        var changed = Math.Abs(current.Length - baseline.Length);
        for (var i = 0; i < Math.Min(current.Length, baseline.Length); i++)
        {
            changed += CountRowDifferences(current[i], baseline[i]);
        }

        return changed;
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
