using System.Text.Json;
using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

// Parses source Dashboard JSON documents into Honua dashboard-package mapping previews.
public sealed class EsriDashboardImportParser
{
    private static readonly string[] ElementCollections = ["widgets", "headerPanel", "selectors"];

    public EsriParseOutcome Parse(string json, string? fileName = null)
    {
        using var parsed = EsriContentImportJson.ParseDocument(
            json,
            "Paste or upload Dashboard JSON to see the element mapping.");
        if (parsed.Failure is { } failure)
        {
            return failure;
        }

        var root = parsed.Document!.RootElement;
        var state = new DashboardScanState();
        foreach (var collection in ElementCollections)
        {
            MapCollection(root, collection, state);
        }

        if (state.Rows.Count == 0)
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
            BuildSummary(state),
            state.Rows,
            []);

        return EsriParseOutcome.Success(result);
    }

    private sealed class DashboardScanState
    {
        public List<EsriMappingRow> Rows { get; } = [];
        public int Selectors { get; set; }
        public int Headers { get; set; }
    }

    private static void MapCollection(JsonElement root, string collection, DashboardScanState state)
    {
        if (!root.TryGetProperty(collection, out var element))
        {
            return;
        }

        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var entry in element.EnumerateArray())
            {
                state.Rows.Add(MapDashboardElement(entry, state));
            }
        }
        else if (element.ValueKind == JsonValueKind.Object)
        {
            state.Rows.Add(MapDashboardElement(element, state));
        }
    }

    private static List<string> BuildSummary(DashboardScanState state)
    {
        var summary = new List<string> { $"{state.Rows.Count} elements" };
        if (state.Selectors > 0)
        {
            summary.Add($"{state.Selectors} selectors");
        }
        if (state.Headers > 0)
        {
            summary.Add($"{state.Headers} header");
        }

        var unsupported = state.Rows.Count(r => r.Fidelity == ImportFidelity.Drop);
        if (unsupported > 0)
        {
            summary.Add($"{unsupported} unsupported widgets");
        }

        return summary;
    }

    private static EsriMappingRow MapDashboardElement(JsonElement element, DashboardScanState state)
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

        var normalized = kind.ToLowerInvariant();
        if (normalized is "header" or "headerpanel")
        {
            state.Headers++;
            return new EsriMappingRow(name, "header", "title bar", ImportFidelity.Clean, "title + logo");
        }

        if (normalized is "selector" or "categoryselector")
        {
            state.Selectors++;
            return new EsriMappingRow(name, "selector", "filter chip", ImportFidelity.Clean, "→ dashboard filter", BoundResource: data);
        }

        return MapStandardWidget(normalized, kind, name, data);
    }

    private static EsriMappingRow MapStandardWidget(string normalized, string kind, string name, string? data) =>
        normalized switch
        {
            "indicator" => new EsriMappingRow(name, "indicator", "KPI", ImportFidelity.Clean, "sum mapped", BoundResource: data),
            "serialchart" => new EsriMappingRow(name, "serialChart", "Vega-Lite area", ImportFidelity.Clean, "time series", BoundResource: data),
            "piechart" => new EsriMappingRow(name, "pieChart", "Vega-Lite arc", ImportFidelity.Clean, "categorical", BoundResource: data),
            "gauge" => new EsriMappingRow(name, "gauge", "KPI · radial", ImportFidelity.Degrade, "gauge → radial KPI (no needle anim)", BoundResource: data),
            "list" => new EsriMappingRow(name, "list", "table widget", ImportFidelity.Clean, "—", BoundResource: data),
            "mapwidget" or "map" => new EsriMappingRow(name, "mapWidget", "embedded map", ImportFidelity.Clean, "links existing map", BoundResource: data),
            "richtext" => new EsriMappingRow(name, "richText (iframe)", null, ImportFidelity.Drop, "arbitrary iframe blocked by policy", Included: false),
            "embeddedcontent" => new EsriMappingRow(name, "embeddedContent", null, ImportFidelity.Drop, "external embed blocked by policy", Included: false),
            _ => new EsriMappingRow(name, kind, null, ImportFidelity.Drop, $"{kind} not supported in dashboard-package.v1", Included: false),
        };
}
