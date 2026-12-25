using Honua.Console.Contracts;

namespace Honua.Console.Shell.Models;

public sealed record ConsoleFileImportCommand
{
    public required byte[] FileContent { get; init; }

    public required string FileName { get; init; }

    public required string TableName { get; init; }

    public string? TargetSchema { get; init; }

    public int? SourceSrid { get; init; }

    public int? TargetSrid { get; init; }

    public int? ExpectedSourceSrid { get; init; }

    public string? AuthorityBinding { get; init; }

    public string? SourceLayer { get; init; }

    public HonuaAdminImportLoadMode LoadMode { get; init; } = HonuaAdminImportLoadMode.CreateOnly;
}

public sealed record ConsoleFileImportLayer(string Name, string? GeometryType, int? Srid);

public sealed record ConsoleFileImportResult : ConsoleOperationResult<ConsoleFileImportResult>
{
    public const string CoordinateSystemMismatchState = "Imported with a different coordinate system";
    public const string QueuedState = "Importing in the background";
    public const string TargetExistsState = "Table already exists";
    public const string LayerNotRefreshedState = "Layer not refreshed";

    public bool RequiresReconciliation => State is ConsoleWriteOutcome.UnverifiedState or CoordinateSystemMismatchState or QueuedState or LayerNotRefreshedState;

    // Lists every table on the connection, published or not, so an unconfirmed import can be checked there.
    public const string TableCheckRoute = "/operate/publishing/quick";

    public const string RecordedImportsRoute = "/operate/data";

    public static ConsoleFileImportResult Unverified(string tableName, HonuaAdminImportLoadMode loadMode) => new()
    {
        State = ConsoleWriteOutcome.UnverifiedState,
        TableName = tableName,
        LoadMode = loadMode,
        Detail = $"honua-server did not confirm the import of table '{tableName}'. It may have finished, may still be running, or may have stopped; the Console cannot tell which. " +
            (loadMode == HonuaAdminImportLoadMode.CreateOnly ? NewTableCheck(tableName) : ExistingTableCheck)
    };

    private const string ExistingTableCheck =
        "Do not import the file again yet. The table was there before this import, so finding it does not show whether the import finished. " +
        "If the table has a layer, open its Dataset and look under Imports for this file and the time you started it. If it is not there, or the table has no layer, the Console cannot tell what happened to the import.";

    private static string NewTableCheck(string tableName) =>
        $"Do not import the file again yet: open Publish a layer and look for table '{tableName}'. If it is listed and was not there before this import, the import finished; publish it from there. " +
        "If it is not listed, the import may still be running: check again later rather than importing the same file twice.";

    public HonuaAdminImportLoadMode LoadMode { get; init; } = HonuaAdminImportLoadMode.CreateOnly;

    public bool TargetExistedBefore => LoadMode != HonuaAdminImportLoadMode.CreateOnly;

    public static ConsoleFileImportResult Queued(string tableName, string jobId) => new()
    {
        State = QueuedState,
        TableName = tableName,
        PendingJobId = jobId,
        Detail = $"honua-server is importing the file into table '{tableName}' in a background job ({jobId}). " +
            "Keep this page open to follow it. Do not import the file again."
    };

    public static ConsoleFileImportResult TargetExists(string tableName) => new()
    {
        State = TargetExistsState,
        TableName = tableName,
        Detail = $"A table named '{tableName}' already exists, and nothing was changed. Replace its rows with this file, add this file's rows to it, or enter another table name."
    };

    public static ConsoleFileImportResult LayerNotRefreshed(string tableName, string? reason) => new()
    {
        State = LayerNotRefreshedState,
        TableName = tableName,
        Detail = string.IsNullOrWhiteSpace(reason)
            ? $"The rows were imported into table '{tableName}', but a layer published from it could not be refreshed and still serves the earlier data."
            : reason
    };

    // Set while honua-server is still running the import as a background job.
    public string? PendingJobId { get; init; }

    public string? AuthorityBinding { get; init; }

    public ConsoleFileImportExpectation? ExpectedCoordinates { get; init; }

    public int? SourceSrid { get; init; }

    public string? TableName { get; init; }

    public string? PhysicalTableName { get; init; }

    public string? Schema { get; init; }

    public long FeatureCount { get; init; }

    public int? StoredSrid { get; init; }

    public bool? Reprojected { get; init; }

    public IReadOnlyList<string> ValidationErrors { get; init; } = [];

    public IReadOnlyList<string> Warnings { get; init; } = [];

    public string? ReportId { get; init; }

    private const string ReportRoutePrefix = "/api/v1/admin/import/reports/";

    public static string? ReportIdFrom(string? reportUrl)
    {
        if (reportUrl is null || !reportUrl.StartsWith(ReportRoutePrefix, StringComparison.Ordinal)) return null;
        var id = reportUrl[ReportRoutePrefix.Length..];
        return id.Length > 0 && id.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_') ? id : null;
    }

    public string? StoredTableName => string.IsNullOrWhiteSpace(PhysicalTableName)
        ? TableName
        : string.IsNullOrWhiteSpace(Schema) ? PhysicalTableName : $"{Schema}.{PhysicalTableName}";
}

public sealed record ConsoleFileImportPreview : ConsoleOperationResult<ConsoleFileImportPreview>
{
    public const string PreviewTooLargeWarning =
        "This file is larger than the server can check before import. Choose its source coordinate system. The server reports the system it stored.";

    public HonuaAdminImportCoordinateSystem? CoordinateSystem { get; init; }

    public string? AuthorityBinding { get; init; }

    public IReadOnlyList<string> Warnings { get; init; } = [];

    public IReadOnlyList<ConsoleFileImportLayer> Layers { get; init; } = [];

    public string? PreviewedLayer { get; init; }
}

public sealed record ConsoleFileImportCoordinates(int? SourceSrid, int? TargetSrid);

public sealed record ConsoleFileImportReceiptCoordinates
{
    public int? SourceSrid { get; init; }

    public int? StoredSrid { get; init; }

    public bool? Reprojected { get; init; }
}

// The coordinate systems the operator chose; the server's receipt must report exactly these.
public sealed record ConsoleFileImportExpectation(int SourceSrid, int StoredSrid)
{
    public bool Matches(ConsoleFileImportReceiptCoordinates reported) =>
        reported.SourceSrid == SourceSrid && reported.StoredSrid == StoredSrid && reported.Reprojected == (StoredSrid != SourceSrid);

    public string MismatchDetail(ConsoleFileImportReceiptCoordinates reported) =>
        $"The server reported source EPSG:{reported.SourceSrid}, stored EPSG:{reported.StoredSrid} and reprojected={reported.Reprojected}; " +
        $"expected source EPSG:{SourceSrid} and stored EPSG:{StoredSrid}. Read the original environment to check the imported table before making another change.";
}
