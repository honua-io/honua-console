namespace Honua.Console.Shell.Models;

public delegate Task<SensorThingsReadResult<StaEntitySet<T>>> SensorThingsPageReader<T>(int skip);

// What a list needs to say how much of it was read.
public interface ISensorThingsListProgress
{
    int RowCount { get; }

    long? Total { get; }

    bool HasMore { get; }

    bool Loading { get; }

    // Why the last page could not be read. The rows read before it stay.
    string? PageFailure { get; }
}

public sealed class SensorThingsPagedList<T>(SensorThingsPageReader<T> readPage) : ISensorThingsListProgress
{
    private readonly List<T> _rows = [];

    // Null until the first page was answered.
    public SensorThingsReadResult<StaEntitySet<T>>? FirstPage { get; private set; }

    public IReadOnlyList<T> Rows => _rows;

    public int RowCount => _rows.Count;

    public long? Total { get; private set; }

    public bool HasMore { get; private set; }

    public bool Loading { get; private set; }

    public string? PageFailure { get; private set; }

    public async Task ReadNextAsync()
    {
        if (Loading) return;
        Loading = true;
        PageFailure = null;
        try
        {
            var page = await readPage(_rows.Count);
            if (FirstPage is not { IsOk: true }) FirstPage = page;
            if (page is { IsOk: true, Value: { } entities }) Append(entities);
            else PageFailure = SensorThingsPresentation.Message(page);
        }
        finally
        {
            Loading = false;
        }
    }

    private void Append(StaEntitySet<T> page)
    {
        _rows.AddRange(page.Value);
        Total = page.Count;
        HasMore = page.Value.Count > 0 && (page.NextLink is not null || page.Count > _rows.Count);
    }
}
