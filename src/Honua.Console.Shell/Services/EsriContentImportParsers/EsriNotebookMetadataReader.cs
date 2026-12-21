using System.Text.Json;

namespace Honua.Console.Shell.Services;

// Reads notebook metadata, cell source, parameter identifiers, and schedule definitions for EsriNotebookImportParser.
internal static class EsriNotebookMetadataReader
{
    internal readonly record struct NotebookRuntime(string DisplayName, bool IsArcpy);

    internal static string? FindSchedule(JsonElement metadata, JsonElement root)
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
    internal static NotebookRuntime ReadRuntime(JsonElement metadata)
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

    internal static string? ReadTitle(JsonElement metadata)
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

    internal static string ReadCellSource(JsonElement cell)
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

    internal static bool UsesArcpy(string source) =>
        source.Contains("import arcpy", StringComparison.OrdinalIgnoreCase)
        || source.Contains("from arcpy", StringComparison.OrdinalIgnoreCase)
        || source.Contains("arcpy.", StringComparison.OrdinalIgnoreCase)
        || source.Contains("arcgis.gis", StringComparison.OrdinalIgnoreCase)
        || source.Contains("from arcgis", StringComparison.OrdinalIgnoreCase);

    internal static bool IsParametersCell(JsonElement cell)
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
    internal static IEnumerable<string> ReadParameterNames(string source)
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

    internal static string DescribeJsonValue(JsonElement value) => value.ValueKind switch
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

    internal static string? FirstNonEmptyLine(string source)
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

    internal static string Truncate(string value, int max) =>
        value.Length <= max ? value : value[..max].TrimEnd() + "…";

    internal static string StripExtension(string fileName)
    {
        var dot = fileName.LastIndexOf('.');
        return dot > 0 ? fileName[..dot] : fileName;
    }
}
