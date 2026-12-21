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

    private sealed class DashboardElementInfo
    {
        public required string NormalizedKind { get; init; }
        public required string Kind { get; init; }
        public required string Name { get; init; }
        public string? Data { get; init; }
    }

    private static EsriMappingRow MapDashboardElement(JsonElement element, DashboardScanState state)
    {
        var kind = EsriContentImportJson.ReadString(element, "type")
            ?? EsriContentImportJson.ReadString(element, "widgetType")
            ?? "element";
        var info = new DashboardElementInfo
        {
            NormalizedKind = kind.ToLowerInvariant(),
            Kind = kind,
            Name = EsriContentImportJson.ReadString(element, "name")
                ?? EsriContentImportJson.ReadString(element, "caption")
                ?? EsriContentImportJson.ReadString(element, "id")
                ?? kind,
            Data = EsriContentImportJson.ReadString(element, "datasetId")
                ?? EsriContentImportJson.ReadString(element, "dataSource"),
        };

        if (info.NormalizedKind is "header" or "headerpanel")
        {
            state.Headers++;
            return new EsriMappingRow(info.Name, "header", "title bar", ImportFidelity.Clean, "title + logo");
        }

        if (info.NormalizedKind is "selector" or "categoryselector")
        {
            state.Selectors++;
            return new EsriMappingRow(info.Name, "selector", "filter chip", ImportFidelity.Clean, "→ dashboard filter", BoundResource: info.Data);
        }

        return MapStandardWidget(info);
    }

    private static EsriMappingRow MapStandardWidget(DashboardElementInfo info) =>
        info.NormalizedKind switch
        {
            "indicator" => new EsriMappingRow(info.Name, "indicator", "KPI", ImportFidelity.Clean, "sum mapped", BoundResource: info.Data),
            "serialchart" => new EsriMappingRow(info.Name, "serialChart", "Vega-Lite area", ImportFidelity.Clean, "time series", BoundResource: info.Data),
            "piechart" => new EsriMappingRow(info.Name, "pieChart", "Vega-Lite arc", ImportFidelity.Clean, "categorical", BoundResource: info.Data),
            "gauge" => new EsriMappingRow(info.Name, "gauge", "KPI · radial", ImportFidelity.Degrade, "gauge → radial KPI (no needle anim)", BoundResource: info.Data),
            "list" => new EsriMappingRow(info.Name, "list", "table widget", ImportFidelity.Clean, "—", BoundResource: info.Data),
            "mapwidget" or "map" => new EsriMappingRow(info.Name, "mapWidget", "embedded map", ImportFidelity.Clean, "links existing map", BoundResource: info.Data),
            "richtext" => new EsriMappingRow(info.Name, "richText (iframe)", null, ImportFidelity.Drop, "arbitrary iframe blocked by policy", Included: false),
            "embeddedcontent" => new EsriMappingRow(info.Name, "embeddedContent", null, ImportFidelity.Drop, "external embed blocked by policy", Included: false),
            _ => new EsriMappingRow(info.Name, info.Kind, null, ImportFidelity.Drop, $"{info.Kind} not supported in dashboard-package.v1", Included: false),
        };
}
