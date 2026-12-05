namespace Honua.Console.Contracts;

// The report honua-server saves for every import, the rows it rejected or repaired, and the imports
// that failed or left rows behind and still need a look.

public sealed record HonuaImportDataset
{
    public string? Schema { get; init; }

    public string Table { get; init; } = string.Empty;

    public string? PhysicalTable { get; init; }
}

public sealed record HonuaImportReport
{
    public string ReportId { get; init; } = string.Empty;

    public HonuaImportDataset Dataset { get; init; } = new();

    public string? RunBy { get; init; }

    public string? SourceName { get; init; }

    public string? SourceFormat { get; init; }

    public string? LoadMode { get; init; }

    public string Outcome { get; init; } = string.Empty;

    public DateTimeOffset? StartedAt { get; init; }

    public DateTimeOffset? FinishedAt { get; init; }

    // Null when a failed import stopped before it finished reading the source.
    public long? RowsRead { get; init; }

    public long RowsStored { get; init; }

    public long RowsRejected { get; init; }

    public long RowsRepaired { get; init; }

    public IReadOnlyDictionary<string, long> Categories { get; init; } = new Dictionary<string, long>();

    public IReadOnlyList<string> Warnings { get; init; } = [];

    public string? ErrorCode { get; init; }

    public string? ErrorMessage { get; init; }

    // More rows had problems than the report lists; the counts and categories stay exact.
    public bool RowListTruncated { get; init; }

    // The rejected-rows download does not hold every rejected row.
    public bool RejectedRowsTruncated { get; init; }
}

public sealed record HonuaImportReportRow
{
    public long Entry { get; init; }

    // The 1-based data row (a CSV header is not counted) or the feature position in the source.
    public long? SourceRow { get; init; }

    public string? FeatureId { get; init; }

    public string? Category { get; init; }

    public string Action { get; init; } = string.Empty;

    public string? Reason { get; init; }

    public string? Field { get; init; }
}

public sealed record HonuaImportReportRowPage
{
    public IReadOnlyList<HonuaImportReportRow> Rows { get; init; } = [];

    public int Offset { get; init; }

    public int Limit { get; init; }

    public long Total { get; init; }
}

public sealed record HonuaImportAttentionItem
{
    public string ReportId { get; init; } = string.Empty;

    public HonuaImportDataset Dataset { get; init; } = new();

    public string Outcome { get; init; } = string.Empty;

    public string Title { get; init; } = string.Empty;

    public string? Summary { get; init; }

    public bool RunByCaller { get; init; }

    public DateTimeOffset? FinishedAt { get; init; }
}

public sealed record HonuaImportReportRowRequest
{
    public required string ReportId { get; init; }

    public int Offset { get; init; }

    public int Limit { get; init; } = 100;
}

public sealed record HonuaRejectedRowsFile
{
    public required string FileName { get; init; }

    public required string ContentType { get; init; }

    public required byte[] Content { get; init; }

    // The server capped the file; it does not hold every rejected row.
    public bool Truncated { get; init; }
}
