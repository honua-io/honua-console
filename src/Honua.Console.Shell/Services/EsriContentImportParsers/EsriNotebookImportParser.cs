using System.Text.Json;
using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

// Parses source notebook (.ipynb) definitions into Honua notebook-package mapping previews
// without claiming a hosted execution capability.
public sealed class EsriNotebookImportParser
{
    public EsriParseOutcome Parse(string json, string? fileName = null)
    {
        if (!EsriContentImportJson.TryParseDocument(
            json,
            "Paste or upload a source notebook (.ipynb) to see the cell mapping.",
            out var doc,
            out var failure))
        {
            return failure;
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return EsriParseOutcome.Failure("A source notebook must be a JSON object with a cells array (the Jupyter .ipynb shape).");
            }

            if (!root.TryGetProperty("cells", out var cells) || cells.ValueKind != JsonValueKind.Array)
            {
                return EsriParseOutcome.Failure("No cells array found in the notebook. Export the source notebook as .ipynb and import that.");
            }

            var metadata = root.TryGetProperty("metadata", out var meta) && meta.ValueKind == JsonValueKind.Object
                ? meta
                : default;

            var rows = new List<EsriMappingRow>();
            var cellCounts = MapCells(cells, rows);
            if (rows.Count == 0)
            {
                return EsriParseOutcome.Failure("The notebook has no cells to import.");
            }

            var stats = new NotebookStats(
                Cells: cellCounts,
                ParameterCount: MapParameters(metadata, cells, rows),
                HasSchedule: MapSchedule(metadata, root, rows),
                RuntimeName: ReadRuntime(metadata).DisplayName);

            var title = EsriContentImportJson.ReadString(root, "title")
                ?? ReadTitle(metadata)
                ?? (fileName is not null ? StripExtension(fileName) : null);

            var result = new EsriConversionResult(
                EsriContentKind.Notebook,
                $"Source notebook · {stats.RuntimeName}",
                fileName ?? "notebook.ipynb",
                "honua.notebook-package.v1",
                EsriContentImportJson.Slugify(title ?? "imported-notebook"),
                BuildSummary(stats),
                rows,
                BuildCarryOver(stats));

            return EsriParseOutcome.Success(result);
        }
    }

    private sealed class NotebookCellCounts
    {
        public int Code { get; set; }
        public int Markdown { get; set; }
        public int Raw { get; set; }
    }

    private readonly record struct NotebookStats(
        NotebookCellCounts Cells,
        int ParameterCount,
        bool HasSchedule,
        string RuntimeName);

    private readonly record struct NotebookRuntime(string DisplayName, bool IsArcpy);

    private static NotebookCellCounts MapCells(JsonElement cells, List<EsriMappingRow> rows)
    {
        var counts = new NotebookCellCounts();
        var index = 0;

        foreach (var cell in cells.EnumerateArray())
        {
            index++;
            var row = MapCell(cell, index, counts);
            if (row is not null)
            {
                rows.Add(row);
            }
        }

        return counts;
    }

    private static EsriMappingRow? MapCell(JsonElement cell, int index, NotebookCellCounts counts)
    {
        if (cell.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var cellType = EsriContentImportJson.ReadString(cell, "cell_type") ?? "code";
        var source = ReadCellSource(cell);
        var label = Truncate(FirstNonEmptyLine(source) ?? $"Cell {index}", 48);

        switch (cellType.ToLowerInvariant())
        {
            case "markdown":
                counts.Markdown++;
                return new EsriMappingRow(label, "markdown cell", "notebook markdown cell", ImportFidelity.Clean, "rendered markdown");
            case "raw":
                counts.Raw++;
                return new EsriMappingRow(label, "raw cell", null, ImportFidelity.Drop, "raw cell not representable · re-add in Studio", Included: false);
            case "code":
            default:
                counts.Code++;
                // Hosted-script imports are preserved in the cell definition, but execution is gated to the server runtime.
                if (UsesArcpy(source))
                {
                    return new EsriMappingRow(
                        label,
                        "code cell · arcpy",
                        "notebook code cell",
                        ImportFidelity.Manual,
                        "uses arcpy · runs on server hosted-arcpy runtime (gated)");
                }

                return new EsriMappingRow(label, "code cell", "notebook code cell", ImportFidelity.Clean, "Python code");
        }
    }

    // Parameters arrive either as a metadata "parameters" object or as a "parameters"-tagged code cell (papermill convention).
    private static int MapParameters(JsonElement metadata, JsonElement cells, List<EsriMappingRow> rows)
    {
        var count = 0;

        if (metadata.ValueKind == JsonValueKind.Object
            && metadata.TryGetProperty("parameters", out var parameters)
            && parameters.ValueKind == JsonValueKind.Object)
        {
            foreach (var parameter in parameters.EnumerateObject())
            {
                count++;
                rows.Add(new EsriMappingRow(
                    parameter.Name,
                    "parameter",
                    "notebook run input",
                    ImportFidelity.Clean,
                    $"default {DescribeJsonValue(parameter.Value)}",
                    BoundResource: parameter.Name));
            }
        }

        if (cells.ValueKind == JsonValueKind.Array)
        {
            foreach (var cell in cells.EnumerateArray())
            {
                if (!IsParametersCell(cell))
                {
                    continue;
                }

                foreach (var name in ReadParameterNames(ReadCellSource(cell)))
                {
                    count++;
                    rows.Add(new EsriMappingRow(
                        name,
                        "parameter (tagged cell)",
                        "notebook run input",
                        ImportFidelity.Clean,
                        "from parameters-tagged cell",
                        BoundResource: name));
                }
            }
        }

        return count;
    }

    // A hosted-notebook task schedule imports as a draft task; running it requires the gated server runtime.
    private static bool MapSchedule(JsonElement metadata, JsonElement root, List<EsriMappingRow> rows)
    {
        var schedule = FindSchedule(metadata, root);
        if (schedule is null)
        {
            return false;
        }

        rows.Add(new EsriMappingRow(
            "Schedule",
            "schedule",
            "scheduled task (draft)",
            ImportFidelity.Manual,
            $"{schedule} · task runs once a hosted-arcpy runtime is bound (gated)",
            BoundResource: schedule));
        return true;
    }

    private static List<string> BuildSummary(NotebookStats stats)
    {
        var summary = new List<string>
        {
            $"{stats.Cells.Code} code cell{(stats.Cells.Code == 1 ? string.Empty : "s")}",
        };
        if (stats.Cells.Markdown > 0)
        {
            summary.Add($"{stats.Cells.Markdown} markdown");
        }
        if (stats.ParameterCount > 0)
        {
            summary.Add($"{stats.ParameterCount} parameter{(stats.ParameterCount == 1 ? string.Empty : "s")}");
        }
        if (stats.HasSchedule)
        {
            summary.Add("scheduled");
        }
        summary.Add(stats.RuntimeName);

        return summary;
    }

    private static List<EsriCarryOver> BuildCarryOver(NotebookStats stats)
    {
        var carryOver = new List<EsriCarryOver>
        {
            new($"{stats.Cells.Code} code cells → notebook cells", stats.Cells.Code > 0),
            new($"{stats.Cells.Markdown} markdown cells", stats.Cells.Markdown > 0),
            new($"{stats.ParameterCount} parameters → run inputs", stats.ParameterCount > 0),
            new("schedule → draft task", stats.HasSchedule),
            new("execution → server hosted-arcpy runtime (gated)", false),
        };
        if (stats.Cells.Raw > 0)
        {
            carryOver.Add(new EsriCarryOver($"{stats.Cells.Raw} raw cells dropped", false));
        }

        return carryOver;
    }

    private static string? FindSchedule(JsonElement metadata, JsonElement root)
    {
        foreach (var container in new[] { metadata, root })
        {
            if (container.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            if (container.TryGetProperty("schedule", out var schedule))
            {
                if (schedule.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(schedule.GetString()))
                {
                    return schedule.GetString();
                }

                if (schedule.ValueKind == JsonValueKind.Object)
                {
                    return EsriContentImportJson.ReadString(schedule, "cron")
                        ?? EsriContentImportJson.ReadString(schedule, "recurrence")
                        ?? EsriContentImportJson.ReadString(schedule, "expression")
                        ?? "recurring";
                }
            }

            foreach (var nestedKey in new[] { "esriNotebook", "esri" })
            {
                if (container.TryGetProperty(nestedKey, out var nested) && nested.ValueKind == JsonValueKind.Object)
                {
                    var nestedSchedule = FindSchedule(nested, default);
                    if (nestedSchedule is not null)
                    {
                        return nestedSchedule;
                    }
                }
            }
        }

        return null;
    }

    // The source format stamps the hosted runtime on notebook metadata; otherwise the kernelspec names it.
    private static NotebookRuntime ReadRuntime(JsonElement metadata)
    {
        if (metadata.ValueKind != JsonValueKind.Object)
        {
            return new NotebookRuntime("Python runtime", false);
        }

        var esriRuntime = EsriContentImportJson.ReadString(metadata, "esriNotebookRuntime");
        if (esriRuntime is null
            && metadata.TryGetProperty("esriNotebook", out var esri) && esri.ValueKind == JsonValueKind.Object)
        {
            esriRuntime = EsriContentImportJson.ReadString(esri, "runtime") ?? EsriContentImportJson.ReadString(esri, "runtimeName");
        }

        if (esriRuntime is not null)
        {
            var isAdvanced = esriRuntime.Contains("Advanced", StringComparison.OrdinalIgnoreCase)
                || esriRuntime.Contains("arcpy", StringComparison.OrdinalIgnoreCase)
                || esriRuntime.Contains("Pro", StringComparison.OrdinalIgnoreCase);
            return new NotebookRuntime(isAdvanced ? "hosted arcpy runtime" : "hosted Python runtime", isAdvanced);
        }

        if (metadata.TryGetProperty("kernelspec", out var kernel) && kernel.ValueKind == JsonValueKind.Object)
        {
            var kernelName = EsriContentImportJson.ReadString(kernel, "display_name") ?? EsriContentImportJson.ReadString(kernel, "name");
            if (kernelName is not null)
            {
                var isArcgis = kernelName.Contains("ArcGIS", StringComparison.OrdinalIgnoreCase)
                    || kernelName.Contains("arcpy", StringComparison.OrdinalIgnoreCase);
                return new NotebookRuntime(isArcgis ? "hosted arcpy runtime" : "Python runtime", isArcgis);
            }
        }

        return new NotebookRuntime("Python runtime", false);
    }

    private static string? ReadTitle(JsonElement metadata)
    {
        if (metadata.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (metadata.TryGetProperty("esriNotebook", out var esri) && esri.ValueKind == JsonValueKind.Object)
        {
            return EsriContentImportJson.ReadString(esri, "title") ?? EsriContentImportJson.ReadString(esri, "name");
        }

        return EsriContentImportJson.ReadString(metadata, "title");
    }

    private static string ReadCellSource(JsonElement cell)
    {
        if (!cell.TryGetProperty("source", out var source))
        {
            return string.Empty;
        }

        return source.ValueKind switch
        {
            JsonValueKind.String => source.GetString() ?? string.Empty,
            JsonValueKind.Array => string.Concat(source.EnumerateArray()
                .Where(e => e.ValueKind == JsonValueKind.String)
                .Select(e => e.GetString())),
            _ => string.Empty,
        };
    }

    private static bool UsesArcpy(string source) =>
        source.Contains("import arcpy", StringComparison.OrdinalIgnoreCase)
        || source.Contains("from arcpy", StringComparison.OrdinalIgnoreCase)
        || source.Contains("arcpy.", StringComparison.OrdinalIgnoreCase)
        || source.Contains("arcgis.gis", StringComparison.OrdinalIgnoreCase)
        || source.Contains("from arcgis", StringComparison.OrdinalIgnoreCase);

    private static bool IsParametersCell(JsonElement cell)
    {
        if (cell.ValueKind != JsonValueKind.Object
            || !cell.TryGetProperty("metadata", out var meta)
            || meta.ValueKind != JsonValueKind.Object
            || !meta.TryGetProperty("tags", out var tags)
            || tags.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        foreach (var tag in tags.EnumerateArray())
        {
            if (tag.ValueKind == JsonValueKind.String
                && string.Equals(tag.GetString(), "parameters", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    // A parameters-tagged cell declares `name = value` assignments, one per line; collect each bare identifier.
    private static IEnumerable<string> ReadParameterNames(string source)
    {
        foreach (var rawLine in source.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            var eq = line.IndexOf('=', StringComparison.Ordinal);
            if (eq <= 0)
            {
                continue;
            }

            var name = line[..eq].Trim();
            if (name.Length > 0 && name.All(c => char.IsLetterOrDigit(c) || c == '_') && !char.IsDigit(name[0]))
            {
                yield return name;
            }
        }
    }

    private static string DescribeJsonValue(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => $"\"{value.GetString()}\"",
        JsonValueKind.Number => value.GetRawText(),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Null => "null",
        JsonValueKind.Array => "[…]",
        JsonValueKind.Object => "{…}",
        _ => "—",
    };

    private static string? FirstNonEmptyLine(string source)
    {
        foreach (var line in source.Split('\n'))
        {
            var trimmed = line.Trim().TrimStart('#', '*', ' ');
            if (trimmed.Length > 0)
            {
                return trimmed;
            }
        }

        return null;
    }

    private static string Truncate(string value, int max) =>
        value.Length <= max ? value : value[..max].TrimEnd() + "…";

    private static string StripExtension(string fileName)
    {
        var dot = fileName.LastIndexOf('.');
        return dot > 0 ? fileName[..dot] : fileName;
    }
}
