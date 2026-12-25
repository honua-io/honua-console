namespace Honua.Console.Contracts;

// SHIM: Synchronous file-import receipts have no published SDK projection; removal is tracked in SDK_SHIM_POLICY.md.
public sealed record HonuaAdminImportResult
{
    public string? PhysicalTableName { get; init; }

    public string? Schema { get; init; }

    public int? SourceSrid { get; init; }

    public int? StoredSrid { get; init; }

    public bool? Reprojected { get; init; }

    public bool Success { get; init; }

    public long FeatureCount { get; init; }

    public string? TableName { get; init; }

    public string? Format { get; init; }

    public string? ErrorMessage { get; init; }

    public IReadOnlyList<HonuaAdminImportValidationIssue> ValidationErrors { get; init; } = [];

    public IReadOnlyList<string> Warnings { get; init; } = [];

    // Set instead of the outcome when the server queued the import as a background job (HTTP 202).
    public string? JobId { get; init; }

    public HonuaAdminImportTargetChange? TargetChange { get; init; }

    public string? ReportUrl { get; init; }
}

public enum HonuaAdminImportLoadMode
{
    CreateOnly,
    Append,
    Replace
}

public sealed record HonuaAdminImportTargetChange
{
    public string? LoadMode { get; init; }

    public bool TargetExisted { get; init; }

    public long RowsBefore { get; init; }

    public long RowsAfter { get; init; }
}

public static class HonuaAdminImportProblemCodes
{
    public const string TargetExists = "import.target_exists";

    // The rows are stored; a layer published from the table still serves the earlier ones.
    public const string PublishedLayerNotRefreshed = "import.published_layer_not_refreshed";

    // The server also uses this for a failure after the rows were stored.
    public const string ServerFault = "import.server_fault";
}
