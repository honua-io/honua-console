namespace Honua.Console.Shell.Models;

public sealed class TypedEntryList
{
    private readonly List<string> _entries = [];

    public IReadOnlyList<string> Entries => _entries;

    public string Typed { get; set; } = string.Empty;

    public void AddTyped()
    {
        var value = Typed.Trim();
        if (value.Length > 0 && !_entries.Contains(value, StringComparer.OrdinalIgnoreCase))
        {
            _entries.Add(value);
        }

        Typed = string.Empty;
    }

    public void Remove(string entry) => _entries.Remove(entry);

    public void Replace(IEnumerable<string>? entries)
    {
        _entries.Clear();
        _entries.AddRange(entries ?? []);
        Typed = string.Empty;
    }

    public void Clear() => Replace([]);
}
