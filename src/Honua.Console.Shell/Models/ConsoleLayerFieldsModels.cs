namespace Honua.Console.Shell.Models;

public sealed record ConsoleLayerFields
{
    public bool Bound { get; init; }

    public string? Detail { get; init; }

    public int LayerId { get; init; }

    public IReadOnlyList<ConsoleLayerField> Fields { get; init; } = [];

    public static ConsoleLayerFields Unbound(string detail) => new() { Bound = false, Detail = detail };
}

public sealed record ConsoleLayerField
{
    public required string Name { get; init; }

    public string? Type { get; init; }

    public string? Alias { get; init; }

    public string? DomainName { get; init; }

    public ConsoleDomainKind DomainKind { get; init; } = ConsoleDomainKind.None;

    public IReadOnlyList<ConsoleCodedValue> CodedValues { get; init; } = [];

    public string? RangeMin { get; init; }

    public string? RangeMax { get; init; }

    public string? MergePolicy { get; init; }

    public string? SplitPolicy { get; init; }

    public string? DefaultValueText { get; init; }

    public bool Hidden { get; init; }

    public bool Removed { get; init; }
}

public enum ConsoleDomainKind
{
    None,
    CodedValue,
    Range
}

public sealed record ConsoleCodedValue(string Code, string Label);

// An empty coded-value list clears the domain.
public sealed record ConsoleCodedValueDomainChange
{
    public required string FieldName { get; init; }

    public required string DomainName { get; init; }

    public IReadOnlyList<ConsoleCodedValue> CodedValues { get; init; } = [];
}

public sealed record ConsoleDomainAuthoring
{
    public required string FieldName { get; init; }

    public string? DomainName { get; init; }

    public ConsoleDomainKind Kind { get; init; } = ConsoleDomainKind.None;

    public IReadOnlyList<ConsoleCodedValue> CodedValues { get; init; } = [];

    public string? RangeMin { get; init; }

    public string? RangeMax { get; init; }

    public string? MergePolicy { get; init; }

    public string? SplitPolicy { get; init; }

    // Clear sends JSON null. Set parses DefaultValueText as a JSON scalar. Unchanged leaves the stored default.
    public ConsoleDefaultValueIntent DefaultValueIntent { get; init; } = ConsoleDefaultValueIntent.Unchanged;

    public string? DefaultValueText { get; init; }
}

public enum ConsoleDefaultValueIntent
{
    Unchanged,
    Clear,
    Set
}

public sealed record ConsoleSetDomainResult : ConsoleOperationResult<ConsoleSetDomainResult>;

// A null Hidden and an Alias that is not marked as changed keep the stored value.
public sealed record ConsoleFieldConfigurationChange
{
    public required string FieldName { get; init; }

    public bool AliasChanged { get; init; } = true;

    public string? Alias { get; init; }

    public bool? Hidden { get; init; }
}

public static class ConsoleLayerFieldTypeFormatter
{
    public static string Format(string? fieldType) => fieldType switch
    {
        null or "" => "—",
        "esriFieldTypeString" => "String",
        "esriFieldTypeInteger" => "Integer",
        "esriFieldTypeSmallInteger" => "Small integer",
        "esriFieldTypeBigInteger" => "Big integer",
        "esriFieldTypeDouble" => "Double",
        "esriFieldTypeSingle" => "Float",
        "esriFieldTypeDate" => "Date",
        "esriFieldTypeDateOnly" => "Date only",
        "esriFieldTypeTimeOnly" => "Time only",
        "esriFieldTypeTimestampOffset" => "Timestamp",
        "esriFieldTypeOID" => "Object ID",
        "esriFieldTypeGlobalID" => "Global ID",
        "esriFieldTypeGUID" => "GUID",
        "esriFieldTypeGeometry" => "Geometry",
        "esriFieldTypeBlob" => "Binary",
        _ => fieldType,
    };
}

public sealed record ConsoleSyncSchemaResult : ConsoleOperationResult<ConsoleSyncSchemaResult>
{
    public bool Unsupported { get; init; }

    public IReadOnlyList<string> AddedFields { get; init; } = [];

    public IReadOnlyList<string> RemovedFields { get; init; } = [];

    public IReadOnlyList<string> UpdatedFields { get; init; } = [];

    // Columns of the source table that the layer does not publish. A sync names them but does not add them.
    public IReadOnlyList<string> UnpublishedSourceColumns { get; init; } = [];

    public int TotalFieldCount { get; init; }

    public static ConsoleSyncSchemaResult NotSupported(string detail) => new()
    {
        Succeeded = false,
        Unsupported = true,
        State = "Unsupported",
        Detail = detail,
    };
}
