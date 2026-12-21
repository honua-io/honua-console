using System.Text.Json;
using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

// Parses source Instant App configurations into Honua app-package mapping previews.
// An unrecognized template id degrades to the Basic mapping, and the bound web map, scene, or group stays a manual binding.
public sealed class EsriInstantAppImportParser
{
    public EsriParseOutcome Parse(string json, string? fileName = null)
    {
        if (!EsriContentImportJson.TryParseDocument(
            json,
            "Paste or upload an Instant App configuration to see the capability mapping.",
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
                return EsriParseOutcome.Failure("Instant App configuration must be a JSON object with a values object.");
            }

            var values = ResolveValuesObject(root);
            var templateId = EsriContentImportJson.ReadString(root, "templateId")
                ?? EsriContentImportJson.ReadString(root, "template")
                ?? EsriContentImportJson.ReadString(values, "templateId");
            var template = ResolveTemplate(templateId);

            var rows = new List<EsriMappingRow> { MapPrimaryContent(values, root) };
            var enabledCount = MapEnabledCapabilities(values, template, rows);

            var title = EsriContentImportJson.ReadString(root, "title")
                ?? EsriContentImportJson.ReadString(values, "title")
                ?? (root.TryGetProperty("item", out var item) ? EsriContentImportJson.ReadString(item, "title") : null);

            var result = new EsriConversionResult(
                EsriContentKind.InstantApp,
                $"Source Instant App · {template.DisplayName}",
                fileName ?? "instant-app.json",
                "honua.app-package.v1",
                EsriContentImportJson.Slugify(title ?? "imported-instant-app"),
                BuildSummary(template, enabledCount, rows),
                rows,
                BuildCarryOver(values, enabledCount));

            return EsriParseOutcome.Success(result);
        }
    }

    private readonly record struct InstantAppCapability(
        string Key,
        string SourceName,
        string SourceType,
        string? TargetName,
        ImportFidelity Fidelity,
        string Note);

    private readonly record struct InstantAppTemplate(
        string DisplayName,
        IReadOnlyList<InstantAppCapability> Capabilities);

    // The two most common Instant App templates. Sidebar adds a docked panel + expression-driven info; Basic
    // is the minimal viewer. Both share the core viewer tools (search, legend, home, zoom, basemap, share).
    private static readonly IReadOnlyList<InstantAppCapability> CoreCapabilities =
    [
        new("search", "Search", "search widget", "app search tool", ImportFidelity.Clean, "address + feature search"),
        new("legend", "Legend", "legend widget", "app legend panel", ImportFidelity.Clean, "—"),
        new("home", "Home", "home widget", "app home/extent tool", ImportFidelity.Clean, "initial extent"),
        new("zoom", "Zoom controls", "zoom widget", "app zoom controls", ImportFidelity.Clean, "—"),
        new("mapZoom", "Zoom controls", "zoom widget", "app zoom controls", ImportFidelity.Clean, "—"),
        new("basemapToggle", "Basemap toggle", "basemapToggle widget", "app basemap switcher", ImportFidelity.Clean, "—"),
        new("basemapSelector", "Basemap selector", "basemapGallery widget", "app basemap switcher", ImportFidelity.Clean, "basemap gallery → switcher"),
        new("share", "Share", "share widget", "app share/embed", ImportFidelity.Clean, "→ Share links"),
        new("scalebar", "Scale bar", "scalebar widget", "app scale bar", ImportFidelity.Clean, "—"),
        new("measure", "Measure", "measurement widget", "app measure tool", ImportFidelity.Clean, "distance + area"),
        new("bookmarks", "Bookmarks", "bookmarks widget", "app bookmarks panel", ImportFidelity.Clean, "from web map"),
        new("layerList", "Layer list", "layerList widget", "app layers panel", ImportFidelity.Clean, "—"),
        new("popup", "Pop-ups", "popup", "app pop-up templates", ImportFidelity.Clean, "from web map"),
        new("header", "Header", "header", "app header bar", ImportFidelity.Clean, "title + logo"),
        new("splash", "Splash screen", "splash", null, ImportFidelity.Drop, "custom splash HTML not supported · re-add in Studio"),
        new("customUrlParam", "Custom URL params", "urlParams", null, ImportFidelity.Drop, "custom URL parameter handling dropped"),
        new("theme", "Theme", "theme", "app theme tokens", ImportFidelity.Degrade, "source theme → nearest Console theme tokens"),
    ];

    private static readonly IReadOnlyList<InstantAppCapability> SidebarExtraCapabilities =
    [
        new("sidebarPanel", "Sidebar panel", "panel", "app side panel", ImportFidelity.Clean, "docked side panel"),
        new("expressions", "Arcade info", "arcade", "app info panel (static)", ImportFidelity.Degrade, "Arcade expression → static info text"),
        new("filter", "Interactive filter", "filter", "app filter panel", ImportFidelity.Degrade, "interactive filter → static filter chips"),
    ];

    // An Instant App stores its template-specific config under "values"; some exports nest it under "config".
    private static JsonElement ResolveValuesObject(JsonElement root)
    {
        if (root.TryGetProperty("values", out var values) && values.ValueKind == JsonValueKind.Object)
        {
            return values;
        }

        if (root.TryGetProperty("config", out var config) && config.ValueKind == JsonValueKind.Object)
        {
            return config;
        }

        return root;
    }

    // The app's primary content: web map, web scene, or a group. The map/scene converts via the Web Map
    // surface, so here it is a manual binding row (pick/import the converted map first).
    private static EsriMappingRow MapPrimaryContent(JsonElement values, JsonElement root)
    {
        var webmap = EsriContentImportJson.ReadString(values, "webmap") ?? EsriContentImportJson.ReadString(root, "webmap");
        var webscene = EsriContentImportJson.ReadString(values, "webscene") ?? EsriContentImportJson.ReadString(root, "webscene");
        var group = EsriContentImportJson.ReadString(values, "group") ?? EsriContentImportJson.ReadString(root, "group");

        if (!string.IsNullOrWhiteSpace(webscene))
        {
            return new EsriMappingRow(
                "Web Scene",
                "webscene",
                null,
                ImportFidelity.Drop,
                "3D web scenes not supported in app-package.v1",
                Included: false);
        }

        if (!string.IsNullOrWhiteSpace(group))
        {
            return new EsriMappingRow(
                "Group gallery",
                "group",
                "app content (gallery)",
                ImportFidelity.Manual,
                "bind the migrated group / maps",
                BoundResource: group);
        }

        return new EsriMappingRow(
            "Web Map",
            "webmap",
            "app primary map",
            ImportFidelity.Manual,
            string.IsNullOrWhiteSpace(webmap) ? "no webmap set · bind a map" : "import via Web Map, then bind",
            BoundResource: webmap);
    }

    // Each enabled capability toggle maps to a Console app panel/tool; disabled toggles are skipped.
    private static int MapEnabledCapabilities(JsonElement values, InstantAppTemplate template, List<EsriMappingRow> rows)
    {
        var count = 0;
        foreach (var capability in template.Capabilities)
        {
            if (!IsCapabilityEnabled(values, capability.Key))
            {
                continue;
            }

            count++;
            rows.Add(new EsriMappingRow(
                capability.SourceName,
                capability.SourceType,
                capability.TargetName,
                capability.Fidelity,
                capability.Note,
                Included: capability.Fidelity != ImportFidelity.Drop));
        }

        return count;
    }

    private static List<EsriCarryOver> BuildCarryOver(JsonElement values, int enabledCount) =>
    [
        new("primary map → app content", true),
        new($"{enabledCount} capabilities", enabledCount > 0),
        new("layout → Console app shell", true),
        new("theme → Console theme tokens", IsCapabilityEnabled(values, "theme") || values.TryGetProperty("theme", out _)),
    ];

    private static List<string> BuildSummary(InstantAppTemplate template, int enabledCount, IReadOnlyList<EsriMappingRow> rows)
    {
        var summary = new List<string>
        {
            template.DisplayName,
            $"{enabledCount} capabilities",
        };
        var dropped = rows.Count(r => r.Fidelity == ImportFidelity.Drop);
        if (dropped > 0)
        {
            summary.Add($"{dropped} unsupported");
        }

        return summary;
    }

    private static InstantAppTemplate ResolveTemplate(string? templateId)
    {
        var id = templateId?.ToLowerInvariant() ?? string.Empty;

        if (id.Contains("sidebar", StringComparison.Ordinal))
        {
            return new InstantAppTemplate("Sidebar", [.. CoreCapabilities, .. SidebarExtraCapabilities]);
        }

        // "instant/basic", "basic", empty, or any other template degrade to the Basic viewer mapping.
        return new InstantAppTemplate("Basic", CoreCapabilities);
    }

    // A capability is enabled when its toggle is a JSON true, a non-empty string, or a non-empty object/array
    // (Instant Apps express widgets as booleans, config objects, or string ids depending on the widget).
    private static bool IsCapabilityEnabled(JsonElement values, string key)
    {
        if (values.ValueKind != JsonValueKind.Object || !values.TryGetProperty(key, out var element))
        {
            return false;
        }

        return element.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Null => false,
            JsonValueKind.String => !string.IsNullOrWhiteSpace(element.GetString()),
            JsonValueKind.Array => element.GetArrayLength() > 0,
            JsonValueKind.Object => element.EnumerateObject().Any(),
            JsonValueKind.Number => element.TryGetDouble(out var n) && n != 0,
            _ => false,
        };
    }
}
