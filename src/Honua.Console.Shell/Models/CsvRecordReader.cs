using System.Text;

namespace Honua.Console.Shell.Models;

// RFC 4180 records: quoted fields may hold commas, doubled quotes and line breaks.
internal static class CsvRecordReader
{
    public static IEnumerable<string[]> Records(string data)
    {
        var record = new RecordBuilder();
        for (var i = 0; i < data.Length; i++)
        {
            if (record.InQuotes && data[i] == '"' && i + 1 < data.Length && data[i + 1] == '"')
            {
                record.AppendEscapedQuote();
                i++;
                continue;
            }

            if (record.Append(data[i]) is { } completed)
            {
                yield return completed;
            }
        }

        if (record.Complete() is { } last)
        {
            yield return last;
        }
    }

    private sealed class RecordBuilder
    {
        private readonly List<string> _values = [];
        private readonly StringBuilder _current = new();
        private bool _hasContent;

        public bool InQuotes { get; private set; }

        public void AppendEscapedQuote() => _current.Append('"');

        // Returns the record a line break completes.
        public string[]? Append(char character)
        {
            if (InQuotes)
            {
                AppendQuoted(character);
                return null;
            }

            switch (character)
            {
                case '"':
                    InQuotes = true;
                    _hasContent = true;
                    return null;
                case ',':
                    _values.Add(_current.ToString().Trim());
                    _current.Clear();
                    _hasContent = true;
                    return null;
                case '\r':
                    return null;
                case '\n':
                    return Complete();
                default:
                    _current.Append(character);
                    return null;
            }
        }

        // Ends the current record; a blank line yields no record.
        public string[]? Complete()
        {
            string[]? record = null;
            if (_hasContent || _current.Length > 0)
            {
                _values.Add(_current.ToString().Trim());
                record = [.. _values];
            }

            _values.Clear();
            _current.Clear();
            _hasContent = false;
            return record;
        }

        private void AppendQuoted(char character)
        {
            if (character == '"')
            {
                InQuotes = false;
            }
            else
            {
                _current.Append(character);
            }
        }
    }
}
