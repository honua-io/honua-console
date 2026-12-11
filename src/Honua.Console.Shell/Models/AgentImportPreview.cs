using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Honua.Console.Shell.Models;

public sealed record AgentImportField(string Name, string Type);

// What an agent's dataset import will create, read from the sealed tool-call arguments so an approver sees rows and fields, not escaped JSON.
public sealed record AgentImportPreview(
    string DatasetName,
    string Format,
    int RowCount,
    string Crs,
    IReadOnlyList<AgentImportField> Fields,
    IReadOnlyList<string> RowColumns,
    IReadOnlyList<IReadOnlyList<string>> FirstRows)
{
    public const string IngestToolName = "honua_ingest_dataset";

    public const int FirstRowLimit = 5;

    public const int FieldLimit = 50;

    public const int CellTextLimit = 200;

    public const string UnknownCrs = "Unknown";

    private const string GeoJsonDefaultCrs = "EPSG:4326 (GeoJSON longitude/latitude)";

    private const string DetectedCrs = "Detected during import";

    public int OmittedFieldCount { get; init; }

    // Returns null for anything that is not a well-formed ingest call, so a malformed proposal still opens with its raw details.
    public static AgentImportPreview? FromExecutionPayload(string? executionPayload)
    {
        if (string.IsNullOrWhiteSpace(executionPayload))
        {
            return null;
        }

        try
        {
            using var payload = JsonDocument.Parse(executionPayload);
            return FromExecutionPayload(payload.RootElement);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static AgentImportPreview? FromExecutionPayload(JsonElement payload)
    {
        try
        {
            if (ReadString(payload, "toolName") != IngestToolName
                || !payload.TryGetProperty("arguments", out var arguments))
            {
                return null;
            }

            if (arguments.ValueKind == JsonValueKind.Object)
            {
                return FromArguments(arguments);
            }

            if (arguments.ValueKind != JsonValueKind.String || arguments.GetString() is not { } text)
            {
                return null;
            }

            using var argumentsDocument = JsonDocument.Parse(text);
            return FromArguments(argumentsDocument.RootElement);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    private static AgentImportPreview? FromArguments(JsonElement arguments)
    {
        var format = ReadString(arguments, "format")?.Trim().ToLowerInvariant();
        if (ReadString(arguments, "data") is not { } data)
        {
            return null;
        }

        var datasetName = ReadString(arguments, "datasetName") ?? "Not named";
        var declaredCrs = DeclaredSourceCrs(arguments);
        return format switch
        {
            "geojson" => FromGeoJson(datasetName, data, declaredCrs),
            "csv" => FromCsv(datasetName, data, declaredCrs ?? DetectedCrs),
            _ => null,
        };
    }

    private static string? DeclaredSourceCrs(JsonElement arguments)
    {
        if (!arguments.TryGetProperty("sourceSrid", out var srid) || srid.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        var code = srid.ValueKind switch
        {
            JsonValueKind.Number when srid.TryGetInt32(out var number) => number,
            JsonValueKind.String when int.TryParse(srid.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out var number) => number,
            _ => 0,
        };
        return code > 0 ? $"EPSG:{code.ToString(CultureInfo.InvariantCulture)}" : UnknownCrs;
    }

    private static AgentImportPreview? FromGeoJson(string datasetName, string data, string? declaredCrs)
    {
        using var document = JsonDocument.Parse(data);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("features", out var features)
            || features.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var columns = new ColumnTypes();
        var geometryTypes = new SortedSet<string>(StringComparer.Ordinal);
        var firstRows = new List<Dictionary<string, string>>();
        var rowCount = 0;
        foreach (var feature in features.EnumerateArray())
        {
            if (feature.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            if (feature.TryGetProperty("geometry", out var geometry) && geometry.ValueKind is not (JsonValueKind.Object or JsonValueKind.Null))
            {
                return null;
            }

            if (ReadString(geometry, "type") is { } geometryType)
            {
                geometryTypes.Add(geometryType);
            }

            var row = rowCount < FirstRowLimit ? new Dictionary<string, string>(StringComparer.Ordinal) : null;
            if (feature.TryGetProperty("properties", out var properties) && properties.ValueKind != JsonValueKind.Null)
            {
                if (properties.ValueKind != JsonValueKind.Object)
                {
                    return null;
                }

                foreach (var property in properties.EnumerateObject())
                {
                    columns.Observe(property.Name, TypeOf(property.Value));
                    row?.TryAdd(property.Name, Bounded(DisplayValue(property.Value)));
                }
            }

            if (row is not null)
            {
                firstRows.Add(row);
            }

            rowCount++;
        }

        var shown = columns.Names.Take(FieldLimit).ToArray();
        var fields = shown.Select(name => new AgentImportField(name, columns.TypeOf(name))).ToList();
        fields.Add(new AgentImportField("geometry", geometryTypes.Count == 0 ? "none" : string.Join(" / ", geometryTypes)));
        var rows = firstRows
            .Select(row => (IReadOnlyList<string>)shown.Select(name => row.GetValueOrDefault(name, string.Empty)).ToArray())
            .ToArray();
        var crs = declaredCrs ?? GeoJsonCrs(root);
        return new AgentImportPreview(datasetName, "GeoJSON", rowCount, crs, fields, shown, rows)
        {
            OmittedFieldCount = columns.Names.Count - shown.Length,
        };
    }

    // A legacy GeoJSON crs member names the source CRS; without one, GeoJSON is longitude/latitude.
    private static string GeoJsonCrs(JsonElement root)
    {
        if (!root.TryGetProperty("crs", out var crs) || crs.ValueKind == JsonValueKind.Null)
        {
            return GeoJsonDefaultCrs;
        }

        return crs.ValueKind == JsonValueKind.Object
            && crs.TryGetProperty("properties", out var properties)
            && ReadString(properties, "name") is { Length: > 0 } name
                ? Bounded(name)
                : UnknownCrs;
    }

    private static AgentImportPreview FromCsv(string datasetName, string data, string crs)
    {
        var columns = new ColumnTypes();
        string[] header = [];
        var firstRows = new List<IReadOnlyList<string>>();
        var rowCount = 0;
        foreach (var record in CsvRecords(data))
        {
            if (header.Length == 0)
            {
                header = record;
                foreach (var name in header)
                {
                    columns.Observe(name, "empty");
                }

                continue;
            }

            for (var column = 0; column < header.Length && column < record.Length; column++)
            {
                if (record[column].Length > 0)
                {
                    columns.Observe(header[column], double.TryParse(record[column], NumberStyles.Float, CultureInfo.InvariantCulture, out _) ? "number" : "text");
                }
            }

            if (rowCount < FirstRowLimit)
            {
                firstRows.Add(record.Take(FieldLimit).Select(Bounded).ToArray());
            }

            rowCount++;
        }

        var shown = header.Take(FieldLimit).ToArray();
        var fields = shown.Select(name => new AgentImportField(name, columns.TypeOf(name) is "empty" ? "text" : columns.TypeOf(name))).ToArray();
        return new AgentImportPreview(datasetName, "CSV", rowCount, crs, fields, shown.Select(Bounded).ToArray(), firstRows)
        {
            OmittedFieldCount = header.Length - shown.Length,
        };
    }

    // RFC 4180 records: quoted fields may hold commas, doubled quotes and line breaks.
    private static IEnumerable<string[]> CsvRecords(string data)
    {
        var values = new List<string>();
        var current = new StringBuilder();
        var quoted = false;
        var recordHasContent = false;
        for (var i = 0; i < data.Length; i++)
        {
            var character = data[i];
            if (quoted)
            {
                if (character == '"' && i + 1 < data.Length && data[i + 1] == '"')
                {
                    current.Append('"');
                    i++;
                }
                else if (character == '"')
                {
                    quoted = false;
                }
                else
                {
                    current.Append(character);
                }

                continue;
            }

            switch (character)
            {
                case '"':
                    quoted = true;
                    recordHasContent = true;
                    break;
                case ',':
                    values.Add(current.ToString().Trim());
                    current.Clear();
                    recordHasContent = true;
                    break;
                case '\r':
                    break;
                case '\n':
                    if (recordHasContent || current.Length > 0)
                    {
                        values.Add(current.ToString().Trim());
                        yield return [.. values];
                    }

                    values.Clear();
                    current.Clear();
                    recordHasContent = false;
                    break;
                default:
                    current.Append(character);
                    break;
            }
        }

        if (recordHasContent || current.Length > 0)
        {
            values.Add(current.ToString().Trim());
            yield return [.. values];
        }
    }

    private static string Bounded(string value) =>
        value.Length <= CellTextLimit ? value : string.Concat(value.AsSpan(0, CellTextLimit), "…");

    private static string TypeOf(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Number => "number",
        JsonValueKind.True or JsonValueKind.False => "true/false",
        JsonValueKind.Object or JsonValueKind.Array => "JSON",
        JsonValueKind.Null => "empty",
        _ => "text",
    };

    private static string DisplayValue(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString() ?? string.Empty,
        JsonValueKind.Null => string.Empty,
        _ => value.GetRawText(),
    };

    private static string? ReadString(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    // Column names in first-seen order with the type every observed value agrees on.
    private sealed class ColumnTypes
    {
        private readonly Dictionary<string, string> _types = new(StringComparer.Ordinal);

        public List<string> Names { get; } = [];

        public void Observe(string name, string observed)
        {
            if (!_types.TryGetValue(name, out var known))
            {
                Names.Add(name);
                _types[name] = observed;
                return;
            }

            _types[name] = known is "empty" ? observed
                : observed == "empty" || observed == known ? known
                : "mixed";
        }

        public string TypeOf(string name) => _types.GetValueOrDefault(name, "text");
    }
}
