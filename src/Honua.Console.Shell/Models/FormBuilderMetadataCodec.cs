using System.Text.Json;
using System.Text.Json.Serialization;
using Honua.Console.Contracts;

namespace Honua.Console.Shell.Models;

internal static class FormBuilderMetadataCodec
{
    public const string FieldUiMetadataKey = "honua.formBuilder.fieldUi";

    private static readonly JsonSerializerOptions CodecOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static Dictionary<string, string>? MergeFieldUiMetadata(
        Dictionary<string, string>? originalMetadata,
        IReadOnlyList<StudioFormFieldEditor> fields,
        string? loadedFieldUi)
    {
        if (loadedFieldUi is not null && SerializeFieldUi(fields) == loadedFieldUi)
        {
            return originalMetadata;
        }

        var entries = BuildUiEntries(fields);
        if (entries.Count == 0)
        {
            if (originalMetadata is null || !originalMetadata.ContainsKey(FieldUiMetadataKey))
            {
                return originalMetadata;
            }

            var stripped = new Dictionary<string, string>(originalMetadata, StringComparer.Ordinal);
            stripped.Remove(FieldUiMetadataKey);
            return stripped.Count == 0 ? null : stripped;
        }

        var merged = originalMetadata is null
            ? new Dictionary<string, string>(StringComparer.Ordinal)
            : new Dictionary<string, string>(originalMetadata, StringComparer.Ordinal);
        merged[FieldUiMetadataKey] = JsonSerializer.Serialize(entries, CodecOptions);
        return merged;
    }

    public static string SerializeFieldUi(IReadOnlyList<StudioFormFieldEditor> fields) =>
        JsonSerializer.Serialize(BuildUiEntries(fields), CodecOptions);

    public static void HydrateFieldUiMetadata(
        Dictionary<string, string>? metadata,
        IReadOnlyList<StudioFormFieldEditor> fields)
    {
        if (metadata is null
            || !metadata.TryGetValue(FieldUiMetadataKey, out var raw)
            || string.IsNullOrWhiteSpace(raw))
        {
            return;
        }

        Dictionary<string, FieldUiPayload>? entries;
        try
        {
            entries = JsonSerializer.Deserialize<Dictionary<string, FieldUiPayload>>(raw, CodecOptions);
        }
        catch (JsonException)
        {
            return;
        }

        if (entries is null)
        {
            return;
        }

        foreach (var field in fields)
        {
            var id = field.FieldId?.Trim();
            if (!string.IsNullOrEmpty(id) && entries.TryGetValue(id, out var ui))
            {
                ApplyUiPayload(field, ui);
            }
        }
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

    private static Dictionary<string, FieldUiPayload> BuildUiEntries(IReadOnlyList<StudioFormFieldEditor> fields)
    {
        var entries = new Dictionary<string, FieldUiPayload>(StringComparer.Ordinal);
        foreach (var field in fields)
        {
            var id = field.FieldId?.Trim();
            if (string.IsNullOrEmpty(id))
            {
                continue;
            }

            var payload = ExtractUiPayload(field);
            if (payload is not null)
            {
                entries[id] = payload;
            }
        }

        return entries;
    }

    private static FieldUiPayload? ExtractUiPayload(StudioFormFieldEditor field)
    {
        var hidden = field.Hidden ? true : (bool?)null;
        var placeholder = NullIfBlank(field.Placeholder);
        var appearance = NullIfBlank(field.Appearance);
        var constraint = string.Equals(field.ConstraintEnforcement?.Trim(), "soft", StringComparison.OrdinalIgnoreCase)
            ? "soft"
            : null;
        var photoNaming = NullIfBlank(field.PhotoNamingPattern);
        var followsSectionRule = StudioFormSectionRule.IsMarkedAsFollowing(field) ? true : (bool?)null;

        if (hidden is null && placeholder is null && appearance is null && constraint is null && photoNaming is null
            && followsSectionRule is null)
        {
            return null;
        }

        return new FieldUiPayload
        {
            Hidden = hidden,
            Placeholder = placeholder,
            Appearance = appearance,
            ConstraintEnforcement = constraint,
            PhotoNamingPattern = photoNaming,
            FollowsSectionRule = followsSectionRule
        };
    }

    private static void ApplyUiPayload(StudioFormFieldEditor field, FieldUiPayload ui)
    {
        field.Hidden = ui.Hidden ?? false;
        field.Placeholder = ui.Placeholder ?? string.Empty;
        field.Appearance = ui.Appearance ?? string.Empty;
        field.ConstraintEnforcement = string.Equals(ui.ConstraintEnforcement, "soft", StringComparison.OrdinalIgnoreCase)
            ? "soft"
            : "hard";
        field.PhotoNamingPattern = ui.PhotoNamingPattern ?? string.Empty;
        field.FollowedSection = ui.FollowsSectionRule == true ? field.Group : string.Empty;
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

        public bool? FollowsSectionRule { get; init; }
    }
}
