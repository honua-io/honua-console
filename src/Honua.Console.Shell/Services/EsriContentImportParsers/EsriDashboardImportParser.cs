using System.Text.Json;
using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

// Parses source Dashboard JSON documents into Honua dashboard-package mapping previews.
public sealed class EsriDashboardImportParser
{
    private static readonly string[] ElementCollections = ["widgets", "headerPanel", "selectors"];

    public EsriParseOutcome Parse(string json, string? fileName = null)
    {
        if (!EsriContentImportJson.TryParseDocument(
            json,
            "Paste or upload Dashboard JSON to see the element mapping.",
            out var doc,
            out var failure))
        {
            return failure;
        }

        using (doc)
        {
            var root = doc.RootElement;
            var rows = new List<EsriMappingRow>();
            var counts = new DashboardCounts();

            foreach (var collection in ElementCollections)
            {
                MapCollection(root, collection, rows, counts);
            }

            if (rows.Count == 0)
            {
                return EsriParseOutcome.Failure("No dashboard widgets/elements found in the Dashboard JSON.");
            }

            var title = EsriContentImportJson.ReadTitle(root);
            var result = new EsriConversionResult(
                EsriContentKind.Dashboard,
                "Source dashboard JSON",
                fileName ?? "dashboard.json",
                "honua.dashboard-package.v1",
                EsriContentImportJson.Slugify(title ?? "imported-dashboard"),
                BuildSummary(rows, counts),
                rows,
                []);

            return EsriParseOutcome.Success(result);
        }
    }

    private sealed class DashboardCounts
    {
        public int Selectors { get; set; }
        public int Headers { get; set; }
    }

    private static void MapCollection(JsonElement root, string collection, List<EsriMappingRow> rows, DashboardCounts counts)
    {
        if (!root.TryGetProperty(collection, out var element))
        {
            return;
        }

        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var entry in element.EnumerateArray())
            {
                rows.Add(MapDashboardElement(entry, counts));
            }
        }
        else if (element.ValueKind == JsonValueKind.Object)
        {
            rows.Add(MapDashboardElement(element, counts));
        }
    }

    private static List<string> BuildSummary(IReadOnlyList<EsriMappingRow> rows, DashboardCounts counts)
    {
        var summary = new List<string> { $"{rows.Count} elements" };
        if (counts.Selectors > 0)
        {
            summary.Add($"{counts.Selectors} selectors");
        }
        if (counts.Headers > 0)
        {
            summary.Add($"{counts.Headers} header");
        }

        var unsupported = rows.Count(r => r.Fidelity == ImportFidelity.Drop);
        if (unsupported > 0)
        {
            summary.Add($"{unsupported} unsupported widgets");
        }

        return summary;
    }

    private static EsriMappingRow MapDashboardElement(JsonElement element, DashboardCounts counts)
    {
        var kind = EsriContentImportJson.ReadString(element, "type")
            ?? EsriContentImportJson.ReadString(element, "widgetType")
            ?? "element";
        var name = EsriContentImportJson.ReadString(element, "name")
            ?? EsriContentImportJson.ReadString(element, "caption")
            ?? EsriContentImportJson.ReadString(element, "id")
            ?? kind;
        var data = EsriContentImportJson.ReadString(element, "datasetId")
            ?? EsriContentImportJson.ReadString(element, "dataSource");

        switch (kind.ToLowerInvariant())
        {
            case "header":
            case "headerpanel":
                counts.Headers++;
                return new EsriMappingRow(name, "header", "title bar", ImportFidelity.Clean, "title + logo");
            case "indicator":
                return new EsriMappingRow(name, "indicator", "KPI", ImportFidelity.Clean, "sum mapped", BoundResource: data);
            case "serialchart":
                return new EsriMappingRow(name, "serialChart", "Vega-Lite area", ImportFidelity.Clean, "time series", BoundResource: data);
            case "piechart":
                return new EsriMappingRow(name, "pieChart", "Vega-Lite arc", ImportFidelity.Clean, "categorical", BoundResource: data);
            case "gauge":
                return new EsriMappingRow(name, "gauge", "KPI · radial", ImportFidelity.Degrade, "gauge → radial KPI (no needle anim)", BoundResource: data);
            case "list":
                return new EsriMappingRow(name, "list", "table widget", ImportFidelity.Clean, "—", BoundResource: data);
            case "mapwidget":
            case "map":
                return new EsriMappingRow(name, "mapWidget", "embedded map", ImportFidelity.Clean, "links existing map", BoundResource: data);
            case "richtext":
                return new EsriMappingRow(name, "richText (iframe)", null, ImportFidelity.Drop, "arbitrary iframe blocked by policy", Included: false);
            case "selector":
            case "categoryselector":
                counts.Selectors++;
                return new EsriMappingRow(name, "selector", "filter chip", ImportFidelity.Clean, "→ dashboard filter", BoundResource: data);
            case "embeddedcontent":
                return new EsriMappingRow(name, "embeddedContent", null, ImportFidelity.Drop, "external embed blocked by policy", Included: false);
            default:
                return new EsriMappingRow(name, kind, null, ImportFidelity.Drop, $"{kind} not supported in dashboard-package.v1", Included: false);
        }
    }
}
