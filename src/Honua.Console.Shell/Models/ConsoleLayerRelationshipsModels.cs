namespace Honua.Console.Shell.Models;

public sealed record ConsoleLayerRelationships
{
    public bool Bound { get; init; }

    public string? Detail { get; init; }

    public int LayerId { get; init; }

    public IReadOnlyList<ConsoleLayerRelationship> Relationships { get; init; } = [];

    public static ConsoleLayerRelationships Unbound(string detail) => new() { Bound = false, Detail = detail };
}

public sealed record ConsoleLayerRelationship
{
    public string? Id { get; init; }

    public string? Name { get; init; }

    // Not edited on the page; carried so a whole-list save keeps the server's values.
    public string? Description { get; init; }

    public int? RelatedLayerId { get; init; }

    public string? Role { get; init; }

    public string? Cardinality { get; init; }

    public string? OriginField { get; init; }

    public string? DestinationField { get; init; }

    public int? EsriRelationshipId { get; init; }

    public bool? Composite { get; init; }
}

public sealed record ConsoleLayerForeignKeys
{
    public bool Supported { get; init; }

    public string? Detail { get; init; }

    public int LayerId { get; init; }

    public string? SchemaName { get; init; }

    public string? TableName { get; init; }

    public IReadOnlyList<ConsoleLayerForeignKeySuggestion> ForeignKeys { get; init; } = [];

    public static ConsoleLayerForeignKeys Unsupported(string? detail = null) => new()
    {
        Supported = false,
        Detail = detail,
    };
}

public sealed record ConsoleLayerForeignKeySuggestion
{
    public string? ConstraintName { get; init; }

    public string? Direction { get; init; }

    public string? OriginField { get; init; }

    public string? DestinationField { get; init; }

    public string? RelatedSchemaName { get; init; }

    public string? RelatedTableName { get; init; }

    public int? RelatedStorageLayerId { get; init; }

    public int? RelatedLayerId { get; init; }

    public string? RelatedLayerName { get; init; }

    public string? SuggestedRole { get; init; }

    public string? SuggestedCardinality { get; init; }

    public string? SuggestedName { get; init; }

    public bool AlreadyConfigured { get; init; }

    public int? EffectiveRelatedLayerId => RelatedStorageLayerId ?? RelatedLayerId;
}

public sealed record ConsoleSetRelationshipsResult : ConsoleOperationResult<ConsoleSetRelationshipsResult>
{
    // The saved list as the server answered it. It can differ from the sent one, for example in the id of a related layer.
    public IReadOnlyList<ConsoleLayerRelationship>? Stored { get; init; }
}
