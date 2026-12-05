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
}

public sealed record ConsoleFileImportLayer(string Name, string? GeometryType, int? Srid);

public sealed record ConsoleFileImportResult : ConsoleOperationResult<ConsoleFileImportResult>
{
    public const string CoordinateSystemMismatchState = "Imported with a different coordinate system";
    public const string QueuedState = "Importing in the background";

    public bool RequiresReconciliation => State is ConsoleWriteOutcome.UnverifiedState or CoordinateSystemMismatchState or QueuedState;

    // Lists every table on the connection, published or not, so an unconfirmed import can be checked there.
    public const string TableCheckRoute = "/operate/publishing/quick";

    public static ConsoleFileImportResult Unverified(string tableName) => new()
    {
        State = ConsoleWriteOutcome.UnverifiedState,
        TableName = tableName,
        Detail = $"honua-server did not confirm the import of table '{tableName}'. It may have finished, may still be running, or may have stopped; the Console cannot tell which. " +
            $"Do not import the file again yet: open Publish a layer and look for table '{tableName}'. If it is listed and was not there before this import, the import finished; publish it from there. " +
            "If it is not listed, the import may still be running: check again later rather than importing the same file twice."
    };

    public static ConsoleFileImportResult Queued(string tableName, string jobId) => new()
    {
        State = QueuedState,
        TableName = tableName,
        PendingJobId = jobId,
        Detail = $"honua-server is importing the file into table '{tableName}' in a background job ({jobId}). " +
            "Keep this page open to follow it. Do not import the file again."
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
