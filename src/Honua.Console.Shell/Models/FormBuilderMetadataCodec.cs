using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Honua.Console.Contracts;

namespace Honua.Console.Shell.Models;

internal static class FormBuilderMetadataCodec
{
    public const string FieldUiMetadataKey = "honua.formBuilder.fieldUi";

    private const string SectionRuleName = "sectionRule";

    private static readonly JsonSerializerOptions CodecOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNameCaseInsensitive = false
    };

    // Changes only the settings that were edited; everything else in the stored entries is kept, known to the builder or not.
    public static Dictionary<string, string>? MergeFieldUiMetadata(
        HonuaFormPackageDocument original,
        IReadOnlyList<StudioFormFieldEditor> fields,
        IReadOnlyList<HonuaFormFieldDefinition> savedFields)
    {
        var stored = ReadEntries(original.Metadata) ?? [];
        var merged = stored.DeepClone().AsObject();
        foreach (var loadedId in original.Fields.Select(field => NullIfBlank(field.FieldId)).OfType<string>())
        {
            if (merged[loadedId] is JsonObject)
            {
                merged.Remove(loadedId);
            }
        }

        foreach (var (field, saved) in fields.Zip(savedFields))
        {
            if (NullIfBlank(field.FieldId) is not { } id)
            {
                continue;
            }

            if (id != NullIfBlank(field.Loaded?.Definition.FieldId))
            {
                merged.Remove(id);
            }

            if (MergeEntry(field, saved.Visibility) is { } entry)
            {
                merged[id] = entry;
            }
        }

        return JsonNode.DeepEquals(merged, stored) ? original.Metadata : WithEntries(original.Metadata, merged);
    }

    public static void HydrateFieldUiMetadata(
        Dictionary<string, string>? metadata,
        IReadOnlyList<StudioFormFieldEditor> fields)
    {
        var entries = ReadEntries(metadata);
        foreach (var field in fields)
        {
            if (NullIfBlank(field.FieldId) is { } id && entries?[id] is JsonObject entry)
            {
                var visibility = field.Loaded?.Definition.Visibility;
                ApplyUiPayload(field, ReadPayload(entry), visibility);
                field.LoadedUi = new StudioFormLoadedFieldUi(entry, SettingsOf(field, visibility));
            }
        }
    }

    private static JsonObject? ReadEntries(Dictionary<string, string>? metadata)
    {
        if (metadata is null || !metadata.TryGetValue(FieldUiMetadataKey, out var raw) || string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        try
        {
            return JsonNode.Parse(raw, documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false }) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static FieldUiPayload ReadPayload(JsonObject entry)
    {
        try
        {
            return entry.Deserialize<FieldUiPayload>(CodecOptions) ?? new FieldUiPayload();
        }
        catch (JsonException)
        {
            return new FieldUiPayload();
        }
    }

    private static Dictionary<string, string>? WithEntries(Dictionary<string, string>? metadata, JsonObject entries)
    {
        var changed = new Dictionary<string, string>(metadata ?? [], StringComparer.Ordinal);
        changed.Remove(FieldUiMetadataKey);
        if (entries.Count > 0)
        {
            changed[FieldUiMetadataKey] = entries.ToJsonString(CodecOptions);
        }

        return changed.Count == 0 ? null : changed;
    }

    private static JsonObject? MergeEntry(StudioFormFieldEditor field, HonuaFormConditionalRule? visibility)
    {
        var settings = SettingsOf(field, visibility);
        var loaded = field.LoadedUi;
        var entry = loaded?.Entry.DeepClone().AsObject() ?? [];
        var loadedSettings = loaded?.Settings ?? [];
        foreach (var name in settings.Concat(loadedSettings).Select(setting => setting.Key).Distinct().ToArray())
        {
            if (JsonNode.DeepEquals(settings[name], loadedSettings[name]))
            {
                continue;
            }

            entry.Remove(name);
            if (settings[name] is { } changed)
            {
                entry[name] = changed.DeepClone();
            }
        }

        if (settings[SectionRuleName] is null && !JsonNode.DeepEquals(RuleNodeOf(visibility), RuleNodeOf(field.Loaded?.Definition.Visibility)))
        {
            entry.Remove(SectionRuleName);
        }

        return entry.Count > 0 || loaded?.Entry.Count == 0 ? entry : null;
    }

    public static void HydrateSectionDescriptions(
        IReadOnlyList<HonuaFormSectionDefinition>? sections,
        Dictionary<string, string> target)
    {
        var list = sections ?? [];
        var uniqueLabels = list
            .Select(ResolveSectionLabel)
            .Where(label => label is not null)
            .GroupBy(label => label!, StringComparer.Ordinal)
            .Where(group => group.Count() == 1)
            .Select(group => group.Key)
            .ToHashSet(StringComparer.Ordinal);

        foreach (var section in list)
        {
            var label = ResolveSectionLabel(section);
            if (label is not null && uniqueLabels.Contains(label) && !string.IsNullOrWhiteSpace(section.Description))
            {
                target[label] = section.Description;
            }
        }
    }

    public static string? ResolveSectionDescription(
        string label,
        string? fallback,
        IReadOnlyDictionary<string, string>? sectionDescriptions)
    {
        if (sectionDescriptions is null || !sectionDescriptions.TryGetValue(label, out var edited))
        {
            return fallback;
        }

        return string.IsNullOrWhiteSpace(edited) ? null : edited.Trim();
    }

    private static JsonObject SettingsOf(StudioFormFieldEditor field, HonuaFormConditionalRule? visibility) =>
        JsonSerializer.SerializeToNode(
            new FieldUiPayload
            {
                Hidden = field.Hidden ? true : null,
                Placeholder = NullIfBlank(field.Placeholder),
                Appearance = NullIfBlank(field.Appearance),
                ConstraintEnforcement = string.Equals(field.ConstraintEnforcement?.Trim(), "soft", StringComparison.OrdinalIgnoreCase) ? "soft" : null,
                PhotoNamingPattern = NullIfBlank(field.PhotoNamingPattern),
                SectionRule = StudioFormSectionRule.IsMarkedAsFollowing(field) ? RuleNodeOf(visibility) : null
            },
            CodecOptions)!.AsObject();

    private static JsonObject? RuleNodeOf(HonuaFormConditionalRule? rule) => rule is null
        ? null
        : new JsonObject
        {
            ["dependsOnFieldId"] = rule.DependsOnFieldId,
            ["operator"] = rule.Operator,
            ["value"] = rule.Value is { } value ? JsonSerializer.SerializeToNode(value) : null
        };

    private static void ApplyUiPayload(StudioFormFieldEditor field, FieldUiPayload ui, HonuaFormConditionalRule? visibility)
    {
        field.Hidden = ui.Hidden ?? false;
        field.Placeholder = ui.Placeholder ?? string.Empty;
        field.Appearance = ui.Appearance ?? string.Empty;
        field.ConstraintEnforcement = string.Equals(ui.ConstraintEnforcement, "soft", StringComparison.OrdinalIgnoreCase)
            ? "soft"
            : "hard";
        field.PhotoNamingPattern = ui.PhotoNamingPattern ?? string.Empty;
        field.FollowedSection = ui.SectionRule is not null && JsonNode.DeepEquals(ui.SectionRule, RuleNodeOf(visibility))
            ? field.Group
            : string.Empty;
    }

    public static string? ResolveSectionLabel(HonuaFormSectionDefinition section) =>
        NullIfBlank(section.Label) ?? NullIfBlank(section.SectionId);

    private static string? NullIfBlank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private sealed record FieldUiPayload
    {
        public bool? Hidden { get; init; }

        public string? Placeholder { get; init; }

        public string? Appearance { get; init; }

        public string? ConstraintEnforcement { get; init; }

        public string? PhotoNamingPattern { get; init; }

        // The rule the field took from its section. A field whose rule has changed since then has a rule of its own.
        [JsonPropertyName(SectionRuleName)]
        public JsonObject? SectionRule { get; init; }
    }
}
