using System.Text.Json;
using System.Text.Json.Nodes;

namespace Honua.Console.Shell.Models;

// Members this editor does not know are carried from the loaded document into the next save.
public static class StudioReportDocument
{
    public const string Format = "honua.report-document.v1";

    private static readonly JsonDocumentOptions ParseOptions = new() { AllowDuplicateProperties = false };

    public static string Serialize(StudioReportEditorState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        var document = StartFrom(state.StoredMembers);
        document["format"] = Format;
        document["title"] = state.Title;
        document["description"] = state.Description;
        document["narrative"] = state.Narrative;
        document["bindings"] = new JsonArray([.. state.Bindings.Select(ToJson)]);
        document["panels"] = new JsonArray([.. state.Panels.Select(ToJson)]);
        return document.ToJsonString();
    }

    // Returns false and leaves the state unchanged when the document holds anything the editor would misread.
    public static bool TryApply(StudioReportEditorState state, string? document)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (Parse(document) is not { } root
            || !HasReadableFormat(root)
            || !HasOnlyText(root, "title", "description", "narrative")
            || ReadObjects(root, "bindings") is not { } bindings
            || ReadObjects(root, "panels") is not { } panels
            || !bindings.All(static binding => HasOnlyText(binding, "alias", "contentRef", "versionPin"))
            || !panels.All(static panel => HasOnlyText(panel, "title", "kind", "bindingAlias")))
        {
            return false;
        }

        state.StoredMembers = root;
        // A publication can be renamed without a new document, so the title it already has wins.
        if (string.IsNullOrWhiteSpace(state.Title))
        {
            state.Title = Text(root, "title");
        }

        state.Description = Text(root, "description");
        state.Narrative = Text(root, "narrative");
        state.Bindings.Clear();
        state.Bindings.AddRange(bindings.Select(ToBinding));
        state.Panels.Clear();
        state.Panels.AddRange(panels.Select(ToPanel));
        return true;
    }

    private static JsonObject? Parse(string? document)
    {
        if (string.IsNullOrWhiteSpace(document))
        {
            return null;
        }

        try
        {
            return JsonNode.Parse(document, documentOptions: ParseOptions) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool HasReadableFormat(JsonObject root) =>
        root.ContainsKey("format")
            ? HasOnlyText(root, "format") && Text(root, "format") == Format
            : root["panels"] is JsonArray;

    private static bool HasOnlyText(JsonObject source, params ReadOnlySpan<string> names)
    {
        foreach (var name in names)
        {
            if (source[name] is { } value && value.GetValueKind() != JsonValueKind.String)
            {
                return false;
            }
        }

        return true;
    }

    private static IReadOnlyList<JsonObject>? ReadObjects(JsonObject root, string name) => root[name] switch
    {
        null => [],
        JsonArray items when items.All(static item => item is JsonObject) => [.. items.Cast<JsonObject>()],
        _ => null
    };

    private static StudioReportBindingEditor ToBinding(JsonObject binding) => new()
    {
        StoredMembers = binding,
        Alias = Text(binding, "alias"),
        ContentRef = Text(binding, "contentRef"),
        VersionPin = Text(binding, "versionPin")
    };

    private static StudioReportPanelEditor ToPanel(JsonObject panel) => new()
    {
        StoredMembers = panel,
        Title = Text(panel, "title"),
        Kind = Text(panel, "kind") is { Length: > 0 } kind ? kind : StudioReportPanelKinds.Chart,
        BindingAlias = Text(panel, "bindingAlias"),
        VegaLiteSpec = panel["chartSpec"] is { } spec && spec.GetValueKind() != JsonValueKind.String
            ? spec.ToJsonString()
            : Text(panel, "chartSpec")
    };

    private static JsonNode ToJson(StudioReportBindingEditor binding)
    {
        var json = StartFrom(binding.StoredMembers);
        json["alias"] = binding.Alias;
        json["contentRef"] = binding.ContentRef;
        SetOrRemove(json, "versionPin", string.IsNullOrWhiteSpace(binding.VersionPin) ? null : binding.VersionPin);
        return json;
    }

    private static JsonNode ToJson(StudioReportPanelEditor panel)
    {
        var json = StartFrom(panel.StoredMembers);
        json["title"] = panel.Title;
        json["kind"] = panel.Kind;
        json["bindingAlias"] = panel.BindingAlias;
        SetOrRemove(json, "chartSpec", panel.IsChart ? ParseChartSpec(panel.VegaLiteSpec) : null);
        return json;
    }

    private static JsonObject StartFrom(JsonObject? storedMembers) =>
        storedMembers?.DeepClone().AsObject() ?? [];

    private static void SetOrRemove(JsonObject target, string name, JsonNode? value)
    {
        if (value is null)
        {
            target.Remove(name);
        }
        else
        {
            target[name] = value;
        }
    }

    private static string Text(JsonObject source, string name) =>
        source[name] is { } value && value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : string.Empty;

    private static JsonNode? ParseChartSpec(string spec)
    {
        if (string.IsNullOrWhiteSpace(spec))
        {
            return null;
        }

        try
        {
            return JsonNode.Parse(spec);
        }
        catch (JsonException)
        {
            // The server rejects the raw text, so an invalid spec is reported and not dropped.
            return spec;
        }
    }
}
