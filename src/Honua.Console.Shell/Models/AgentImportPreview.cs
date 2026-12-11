using System.Globalization;
using System.Text.Json;

namespace Honua.Console.Shell.Models;

public sealed record AgentImportField(string Name, string Type);

// What an agent's dataset import will create, read from the sealed tool-call arguments so an approver sees rows and fields, not escaped JSON.
public sealed record AgentImportPreview
{
    public const string IngestToolName = "honua_ingest_dataset";

    public const int FirstRowLimit = 5;

    public const int FieldLimit = 50;

    public const int CellTextLimit = 200;

    public const string UnknownCrs = "Unknown";

    private const string GeoJsonDefaultCrs = "EPSG:4326 (GeoJSON longitude/latitude)";

    private const string DetectedCrs = "Detected during import";

    public required string DatasetName { get; init; }

    public required string Format { get; init; }

    public required int RowCount { get; init; }

    public required string Crs { get; init; }

    public required IReadOnlyList<AgentImportField> Fields { get; init; }

    public required IReadOnlyList<string> RowColumns { get; init; }

    public required IReadOnlyList<IReadOnlyList<string>> FirstRows { get; init; }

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
        if (FeaturesOf(root) is not { } features)
        {
            return null;
        }

        var sample = new GeoJsonSample();
        foreach (var feature in features.EnumerateArray())
        {
            if (!sample.TryAdd(feature))
            {
                return null;
            }
        }

        return sample.ToPreview(datasetName, declaredCrs ?? GeoJsonCrs(root));
    }

    private static JsonElement? FeaturesOf(JsonElement root) =>
        root.ValueKind == JsonValueKind.Object
        && root.TryGetProperty("features", out var features)
        && features.ValueKind == JsonValueKind.Array
            ? features
            : null;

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
        var sample = new CsvSample();
        foreach (var record in CsvRecordReader.Records(data))
        {
            sample.Add(record);
        }

        return sample.ToPreview(datasetName, crs);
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

    // The first features of a GeoJSON FeatureCollection; TryAdd rejects a feature that is not GeoJSON.
    private sealed class GeoJsonSample
    {
        private readonly ColumnTypes _columns = new();
        private readonly SortedSet<string> _geometryTypes = new(StringComparer.Ordinal);
        private readonly List<Dictionary<string, string>> _firstRows = [];
        private int _rowCount;

        public bool TryAdd(JsonElement feature)
        {
            if (feature.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            if (feature.TryGetProperty("geometry", out var geometry) && geometry.ValueKind is not (JsonValueKind.Object or JsonValueKind.Null))
            {
                return false;
            }

            if (ReadString(geometry, "type") is { } geometryType)
            {
                _geometryTypes.Add(geometryType);
            }

            var row = _rowCount < FirstRowLimit ? new Dictionary<string, string>(StringComparer.Ordinal) : null;
            if (!TryObserveProperties(feature, row))
            {
                return false;
            }

            if (row is not null)
            {
                _firstRows.Add(row);
            }

            _rowCount++;
            return true;
        }

        public AgentImportPreview ToPreview(string datasetName, string crs)
        {
            var shown = _columns.Names.Take(FieldLimit).ToArray();
            var fields = shown.Select(name => new AgentImportField(name, _columns.TypeOf(name))).ToList();
            fields.Add(new AgentImportField("geometry", _geometryTypes.Count == 0 ? "none" : string.Join(" / ", _geometryTypes)));
            var rows = _firstRows
                .Select(row => (IReadOnlyList<string>)shown.Select(name => row.GetValueOrDefault(name, string.Empty)).ToArray())
                .ToArray();
            return new AgentImportPreview
            {
                DatasetName = datasetName,
                Format = "GeoJSON",
                RowCount = _rowCount,
                Crs = crs,
                Fields = fields,
                RowColumns = shown,
                FirstRows = rows,
                OmittedFieldCount = _columns.Names.Count - shown.Length,
            };
        }

        private bool TryObserveProperties(JsonElement feature, Dictionary<string, string>? row)
        {
            if (!feature.TryGetProperty("properties", out var properties) || properties.ValueKind == JsonValueKind.Null)
            {
                return true;
            }

            if (properties.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            foreach (var property in properties.EnumerateObject())
            {
                _columns.Observe(property.Name, TypeOf(property.Value));
                row?.TryAdd(property.Name, Bounded(DisplayValue(property.Value)));
            }

            return true;
        }
    }

    // A CSV header and its first rows, typing each column from the values it holds.
    private sealed class CsvSample
    {
        private readonly ColumnTypes _columns = new();
        private readonly List<IReadOnlyList<string>> _firstRows = [];
        private string[] _header = [];
        private int _rowCount;

        public void Add(string[] record)
        {
            if (_header.Length == 0)
            {
                ReadHeader(record);
                return;
            }

            ObserveValues(record);
            if (_rowCount < FirstRowLimit)
            {
                _firstRows.Add(record.Take(FieldLimit).Select(Bounded).ToArray());
            }

            _rowCount++;
        }

        public AgentImportPreview ToPreview(string datasetName, string crs)
        {
            var shown = _header.Take(FieldLimit).ToArray();
            return new AgentImportPreview
            {
                DatasetName = datasetName,
                Format = "CSV",
                RowCount = _rowCount,
                Crs = crs,
                Fields = shown.Select(name => new AgentImportField(name, _columns.TypeOf(name) is "empty" ? "text" : _columns.TypeOf(name))).ToArray(),
                RowColumns = shown.Select(Bounded).ToArray(),
                FirstRows = _firstRows,
                OmittedFieldCount = _header.Length - shown.Length,
            };
        }

        private void ReadHeader(string[] record)
        {
            _header = record;
            foreach (var name in _header)
            {
                _columns.Observe(name, "empty");
            }
        }

        private void ObserveValues(string[] record)
        {
            for (var column = 0; column < _header.Length && column < record.Length; column++)
            {
                if (record[column].Length > 0)
                {
                    _columns.Observe(_header[column], double.TryParse(record[column], NumberStyles.Float, CultureInfo.InvariantCulture, out _) ? "number" : "text");
                }
            }
        }
    }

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
