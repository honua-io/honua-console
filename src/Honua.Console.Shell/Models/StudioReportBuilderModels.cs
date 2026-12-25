using System.Text.Json;
using System.Text.Json.Nodes;
using Honua.Console.Contracts;

namespace Honua.Console.Shell.Models;

public sealed class StudioReportEditorState
{
    public string? PublicationId { get; set; }

    public string RouteSlug { get; set; } = string.Empty;

    // Empty until the first publish.
    public string ETag { get; set; } = string.Empty;

    public long ActiveRevision { get; set; }

    public string Title { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    public string Narrative { get; set; } = string.Empty;

    public string Visibility { get; set; } = StudioReportVisibilities.Private;

    public bool Embeddable { get; set; }

    public bool AnonymousSharing { get; private set; }

    public List<StudioReportBindingEditor> Bindings { get; } = [];

    public List<StudioReportPanelEditor> Panels { get; } = [];

    public string PreviewBreakpoint { get; set; } = StudioReportBreakpoints.Desktop;

    public bool IsPublished => !string.IsNullOrWhiteSpace(PublicationId);

    // A published report can be saved only after its live content was read into this state.
    public bool ContentLoaded { get; set; }

    public string? ContentIssue { get; set; }

    public HonuaContentPublicationVersion? StoredVersion { get; init; }

    public StudioReportAccess? StoredAccess { get; private set; }

    // Republishing keeps the stored access settings; only a policy update changes them.
    public bool HasPendingAccessChange =>
        IsPublished && StoredAccess is { } stored && stored != new StudioReportAccess { Visibility = Visibility, Embeddable = Embeddable };

    internal JsonObject? StoredMembers { get; set; }

    public void Adopt(StudioReportPublicationView publication)
    {
        ArgumentNullException.ThrowIfNull(publication);

        ContentLoaded |= !IsPublished;
        PublicationId = publication.PublicationId;
        RouteSlug = publication.RouteSlug;
        ActiveRevision = publication.ActiveRevision;
        ETag = publication.Etag;
        Visibility = publication.Visibility;
        Embeddable = publication.Embeddable;
        AnonymousSharing = publication.AnonymousSharing;
        StoredAccess = new StudioReportAccess { Visibility = publication.Visibility, Embeddable = publication.Embeddable };
    }
}

public sealed record StudioReportAccess
{
    public required string Visibility { get; init; }

    public bool Embeddable { get; init; }
}

public sealed class StudioReportBindingEditor
{
    public string Alias { get; set; } = string.Empty;

    public string ContentRef { get; set; } = string.Empty;

    // Blank means the latest published version at publish time.
    public string VersionPin { get; set; } = string.Empty;

    internal JsonObject? StoredMembers { get; init; }
}

public sealed class StudioReportPanelEditor
{
    public string Title { get; set; } = string.Empty;

    public string Kind { get; set; } = StudioReportPanelKinds.Chart;

    public string BindingAlias { get; set; } = string.Empty;

    public string VegaLiteSpec { get; set; } = string.Empty;

    public bool IsChart =>
        string.Equals(Kind, StudioReportPanelKinds.Chart, StringComparison.OrdinalIgnoreCase);

    internal JsonObject? StoredMembers { get; init; }
}

public static class StudioReportPanelKinds
{
    public const string Chart = "chart";
    public const string Map = "map";
    public const string Table = "table";
    public const string Filter = "filter";

    public static IReadOnlyList<string> All { get; } = [Chart, Map, Table, Filter];
}

public static class StudioReportBreakpoints
{
    public const string Desktop = "desktop";
    public const string Narrow = "narrow";

    public static IReadOnlyList<string> All { get; } = [Desktop, Narrow];
}

public static class StudioReportVisibilities
{
    public const string Private = "private";
    public const string Organization = "organization";
    public const string Team = "team";
    public const string Public = "public";

    public static IReadOnlyList<string> All { get; } = [Private, Organization, Team, Public];
}

public static class StudioReportChartSpec
{
    public const string VegaLiteSchema = "https://vega.github.io/schema/vega-lite/v6.json";

    private static readonly JsonSerializerOptions SpecOptions = new() { WriteIndented = true };

    public static string DefaultBarChart(string dimension = "category", string measure = "value")
    {
        var spec = new Dictionary<string, object?>
        {
            ["$schema"] = VegaLiteSchema,
            ["mark"] = "bar",
            ["encoding"] = new Dictionary<string, object?>
            {
                ["x"] = new Dictionary<string, object?> { ["field"] = dimension, ["type"] = "nominal" },
                ["y"] = new Dictionary<string, object?> { ["field"] = measure, ["type"] = "quantitative" }
            }
        };

        return JsonSerializer.Serialize(spec, SpecOptions);
    }

    public static bool DeclaresVegaLiteSchema(string? spec)
    {
        if (string.IsNullOrWhiteSpace(spec))
        {
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(spec);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("$schema", out var schema)
                && schema.ValueKind == JsonValueKind.String
                && (schema.GetString()?.Contains("vega-lite", StringComparison.OrdinalIgnoreCase) ?? false);
        }
        catch (JsonException)
        {
            return false;
        }
    }
}

public sealed record StudioReportPublishReadiness(bool CanPublish, IReadOnlyList<string> UnmetRequirements);

public static class StudioReportPublishEvaluator
{
    public static StudioReportPublishReadiness Evaluate(StudioReportEditorState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        if (state.IsPublished && !state.ContentLoaded)
        {
            return new StudioReportPublishReadiness(false, [state.ContentIssue ?? "Load the saved report content first."]);
        }

        var unmet = new List<string>();

        if (state.HasPendingAccessChange)
        {
            unmet.Add("Choose Update policy to apply the changed visibility or embedding. Republishing does not change them.");
        }

        if (string.IsNullOrWhiteSpace(state.Title))
        {
            unmet.Add("Give the report a title.");
        }

        if (state.Panels.Count == 0)
        {
            unmet.Add("Add at least one panel.");
        }

        var aliases = state.Bindings
            .Select(binding => binding.Alias)
            .Where(alias => !string.IsNullOrWhiteSpace(alias))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (state.Bindings.Any(binding =>
                string.IsNullOrWhiteSpace(binding.Alias) || string.IsNullOrWhiteSpace(binding.ContentRef)))
        {
            unmet.Add("Give every data binding an alias and a content reference.");
        }

        unmet.AddRange(state.Panels.SelectMany(panel => UnmetFor(panel, aliases)));
        return new StudioReportPublishReadiness(unmet.Count == 0, unmet);
    }

    private static IEnumerable<string> UnmetFor(StudioReportPanelEditor panel, IReadOnlySet<string> aliases)
    {
        if (string.IsNullOrWhiteSpace(panel.BindingAlias) || !aliases.Contains(panel.BindingAlias))
        {
            yield return $"Bind panel \"{PanelLabel(panel)}\" to a declared data binding.";
        }

        if (panel.IsChart && !StudioReportChartSpec.DeclaresVegaLiteSchema(panel.VegaLiteSpec))
        {
            yield return $"Chart panel \"{PanelLabel(panel)}\" must declare a Vega-Lite spec.";
        }
    }

    private static string PanelLabel(StudioReportPanelEditor panel) =>
        string.IsNullOrWhiteSpace(panel.Title) ? $"untitled {panel.Kind}" : panel.Title;
}

public sealed record StudioReportCommandResult(
    bool Succeeded,
    string Message,
    StudioReportPublicationView? Publication = null,
    StudioReportCapabilityState? Issue = null,
    IReadOnlyList<HonuaFieldValidationError>? FieldErrors = null)
{
    // The publication as it is now, when the change was refused because it had changed.
    public StudioReportPublicationView? Changed { get; init; }

    // The change was sent, and no answer says whether the server made it.
    public string? UnconfirmedReason { get; init; }

    public bool Unconfirmed => UnconfirmedReason is not null;
}
