using System.Globalization;
using System.Text;
using Honua.Console.Contracts;

namespace Honua.Console.Shell.Models;

// The builder shows sections by name only; this pairs each name with the section id it is saved under.
internal sealed class StudioFormSectionLayout
{
    private readonly StudioFormEditorState _state;
    private readonly HonuaFormSectionDefinition[] _savedSections;
    private readonly Dictionary<string, string> _savedLabelById;
    private readonly Dictionary<string, string> _idByLabel = new(StringComparer.Ordinal);

    public StudioFormSectionLayout(StudioFormEditorState state)
    {
        _state = state;
        _savedSections = SavedSections(state);
        _savedLabelById = _savedSections.ToDictionary(section => section.SectionId!, LabelOf, StringComparer.Ordinal);
        var usedIds = IdsOf(state.OriginalDocument?.Sections);
        // Two sections can have one name; a new field then joins the one that still holds fields it was saved with.
        foreach (var section in _savedSections.OrderByDescending(HoldsFieldsItWasSavedWith))
        {
            _idByLabel.TryAdd(LabelOf(section), section.SectionId!);
        }

        foreach (var label in state.Fields.Select(GroupOf).OfType<string>().Where(label => !_idByLabel.ContainsKey(label)).Distinct().ToArray())
        {
            _idByLabel.Add(label, CreateId(Slug(label), usedIds));
        }
    }

    public static void MergeInto(StudioFormEditorState state, string oldLabel, string newLabel)
    {
        foreach (var field in state.Fields.Where(field => GroupOf(field) == oldLabel).ToArray())
        {
            StudioFormSectionRule.Move(state.Fields, field, newLabel);
        }

        // The builder now shows one section, so a saved section left without fields must not take any back later.
        RetireSections(state, oldLabel);
    }

    public static bool Rename(StudioFormEditorState state, string oldLabel, string newLabel)
    {
        var savedSections = SavedSections(state);
        if (state.Fields.Any(field => GroupOf(field) == newLabel)
            || savedSections.Any(section => LabelOf(section) == newLabel && !HadFieldsWhenLoaded(state, section)))
        {
            MergeInto(state, oldLabel, newLabel);
            return true;
        }

        foreach (var field in state.Fields.Where(field => GroupOf(field) == oldLabel).ToArray())
        {
            field.FollowedSection = StudioFormSectionRule.IsMarkedAsFollowing(field) ? newLabel : string.Empty;
            field.Group = newLabel;
        }

        // The builder now shows one section, so a saved section left without fields must not take any back later.
        RetireSections(state, newLabel);
        state.SectionDescriptions.Remove(newLabel);
        foreach (var section in savedSections.Where(section => LabelOf(section) == oldLabel))
        {
            state.RenamedSections[section.SectionId!] = newLabel;
        }

        return false;
    }

    public static void Remove(StudioFormEditorState state, string label)
    {
        RetireSections(state, label);
        foreach (var field in state.Fields.Where(field => GroupOf(field) == label))
        {
            StudioFormSectionRule.Move(state.Fields, field, sectionName: null);
        }
    }

    private static void RetireSections(StudioFormEditorState state, string label) =>
        state.RemovedSectionIds.UnionWith(
            SavedSections(state).Where(section => LabelOf(section) == label).Select(section => section.SectionId!));

    // The server accepts sections that share an id or have none, and compares ids without case; the builder needs one id per section.
    public static HonuaFormPackageDocument WithDistinctSectionIds(HonuaFormPackageDocument document)
    {
        var sections = document.Sections ?? [];
        var usedIds = IdsOf(sections);
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var separated = sections
            .Select(section => (Saved: section, Id: !string.IsNullOrWhiteSpace(section.SectionId) && seenIds.Add(section.SectionId)
                ? section.SectionId
                : CreateId(NullIfBlank(section.SectionId) ?? Slug(section.Label ?? string.Empty), usedIds)))
            .ToArray();

        return document with
        {
            Sections = separated.Select(section => section.Saved with { SectionId = section.Id }).ToArray(),
            Fields = (document.Fields ?? []).Select(field => field with { SectionId = IdOfSectionHolding(field) }).ToArray()
        };

        string? IdOfSectionHolding(HonuaFormFieldDefinition field) =>
            separated
                .Where(section => !string.IsNullOrWhiteSpace(field.SectionId)
                    && string.Equals(section.Saved.SectionId, field.SectionId, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(section => Lists(section.Saved, field))
                .ThenByDescending(section => section.Saved.SectionId == field.SectionId)
                .Select(section => section.Id)
                .FirstOrDefault() ?? field.SectionId;
    }

    // The server also counts a field as part of a section that only lists it.
    public static string? SectionIdOf(HonuaFormFieldDefinition field, IReadOnlyList<HonuaFormSectionDefinition> sections) =>
        NullIfBlank(field.SectionId) is null
            ? sections.FirstOrDefault(section => Lists(section, field))?.SectionId
            : field.SectionId;

    public static string LabelFor(string? sectionId, IReadOnlyList<HonuaFormSectionDefinition> sections)
    {
        if (string.IsNullOrWhiteSpace(sectionId))
        {
            return string.Empty;
        }

        return sections.FirstOrDefault(section => section.SectionId == sectionId) is { } match ? LabelOf(match) : sectionId;
    }

    public string? IdFor(StudioFormFieldEditor field)
    {
        if (GroupOf(field) is not { } label)
        {
            return null;
        }

        return _savedLabelById.TryGetValue(field.OriginalSectionId, out var savedLabel) && savedLabel == label
            ? field.OriginalSectionId
            : _idByLabel[label];
    }

    public string? SavedIdFor(StudioFormFieldEditor field)
    {
        var id = IdFor(field);
        return field.Loaded is { } loaded && id == field.OriginalSectionId ? loaded.Definition.SectionId : id;
    }

    public HonuaFormSectionDefinition[] BuildSections()
    {
        var fieldsBySection = _state.Fields.ToLookup(IdFor, StringComparer.Ordinal);
        var kept = _savedSections
            .Where(section => fieldsBySection.Contains(section.SectionId) || !HadFieldsWhenLoaded(_state, section))
            .ToArray();
        // Descriptions are edited by name, so an edit cannot be matched to one of several sections with that name.
        var sharedLabels = kept.CountBy(LabelOf).Where(count => count.Value > 1).Select(count => count.Key).ToHashSet();
        var updated = kept.Select(section => section with
        {
            Label = fieldsBySection.Contains(section.SectionId) ? LabelOf(section) : section.Label,
            Description = sharedLabels.Contains(LabelOf(section)) ? section.Description : DescriptionOf(LabelOf(section), section.Description),
            FieldIds = FieldIdsOf(section, fieldsBySection[section.SectionId])
        });
        var added = _idByLabel
            .Where(entry => !_savedLabelById.ContainsKey(entry.Value))
            .Select(entry => new HonuaFormSectionDefinition
            {
                SectionId = entry.Value,
                Label = entry.Key,
                Description = DescriptionOf(entry.Key, savedDescription: null),
                FieldIds = DistinctIds(fieldsBySection[entry.Value].Select(field => field.FieldId))
            });
        return [.. updated, .. added];
    }

    private static HonuaFormSectionDefinition[] SavedSections(StudioFormEditorState state) =>
        (state.OriginalDocument?.Sections ?? [])
            .Where(section => !string.IsNullOrWhiteSpace(section.SectionId) && !state.RemovedSectionIds.Contains(section.SectionId))
            .Select(section => state.RenamedSections.TryGetValue(section.SectionId!, out var label) ? section with { Label = label } : section)
            .ToArray();

    private static string LabelOf(HonuaFormSectionDefinition section) =>
        FormBuilderMetadataCodec.ResolveSectionLabel(section)!;

    private static string? GroupOf(StudioFormFieldEditor field) => NullIfBlank(field.Group);

    private static string? NullIfBlank(string? value) => StudioFormPackageMapper.NullIfBlank(value);

    // The saved list can have its own order and name fields of other sections, so it is kept until a field in it or in the section is edited.
    private string[] FieldIdsOf(HonuaFormSectionDefinition section, IEnumerable<StudioFormFieldEditor> members)
    {
        var savedSections = _state.OriginalDocument!.Sections;
        var savedFields = _state.OriginalDocument.Fields;
        var loadedPlaces = savedFields
            .Select((field, position) => (position, Id: field.FieldId ?? string.Empty, SectionId: SectionIdOf(field, savedSections) ?? string.Empty))
            .Where(place => place.SectionId == section.SectionId || Lists(section, savedFields[place.position]));
        var currentPlaces = _state.Fields
            .Select(field => (Field: field, Id: field.FieldId, SectionId: IdFor(field) ?? string.Empty))
            .Where(place => place.SectionId == section.SectionId || (place.Field.Loaded is { } loaded && Lists(section, loaded.Definition)))
            .Select(place => (Array.FindIndex(savedFields, saved => ReferenceEquals(saved, place.Field.Loaded?.Definition)), place.Id, place.SectionId));

        return loadedPlaces.SequenceEqual(currentPlaces)
            ? (section.FieldIds ?? []).Where(id => Array.Exists(savedFields, field => IsSameId(field.FieldId, id))).ToArray()
            : DistinctIds(members.Select(field => field.FieldId));
    }

    private static bool IsSameId(string? left, string? right) => StudioFormPackageMapper.IsSameId(left, right);

    private static string[] DistinctIds(IEnumerable<string?> fieldIds) =>
        fieldIds.Select(NullIfBlank).OfType<string>().Distinct(StringComparer.Ordinal).ToArray();

    private static bool HadFieldsWhenLoaded(StudioFormEditorState state, HonuaFormSectionDefinition section) =>
        FieldsWhenLoaded(state, section).Any();

    private static IEnumerable<HonuaFormFieldDefinition> FieldsWhenLoaded(StudioFormEditorState state, HonuaFormSectionDefinition section)
    {
        var document = state.OriginalDocument!;
        return (document.Fields ?? []).Where(field => SectionIdOf(field, document.Sections) == section.SectionId);
    }

    private static bool Lists(HonuaFormSectionDefinition section, HonuaFormFieldDefinition field) =>
        !string.IsNullOrWhiteSpace(field.FieldId) && (section.FieldIds ?? []).Contains(field.FieldId, StringComparer.OrdinalIgnoreCase);

    private bool HoldsFieldsItWasSavedWith(HonuaFormSectionDefinition section) =>
        _state.Fields.Any(field => field.OriginalSectionId == section.SectionId && GroupOf(field) == LabelOf(section));

    private string? DescriptionOf(string label, string? savedDescription) =>
        FormBuilderMetadataCodec.ResolveSectionDescription(label, savedDescription, _state.SectionDescriptions);

    private static HashSet<string> IdsOf(IReadOnlyList<HonuaFormSectionDefinition>? sections) =>
        (sections ?? []).Select(section => section.SectionId).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static string CreateId(string preferredId, HashSet<string> usedIds)
    {
        var id = preferredId;
        for (var suffix = 2; !usedIds.Add(id); suffix++)
        {
            id = $"{preferredId}-{suffix.ToString(CultureInfo.InvariantCulture)}";
        }

        return id;
    }

    private static string Slug(string label)
    {
        var builder = new StringBuilder(label.Length);
        foreach (var character in label)
        {
            if (char.IsAsciiLetterOrDigit(character))
            {
                builder.Append(char.ToLowerInvariant(character));
            }
            else if (character is '-' or '_')
            {
                builder.Append(character);
            }
            else if (char.IsWhiteSpace(character))
            {
                builder.Append('-');
            }
        }

        var slug = builder.ToString().Trim('-');
        return slug.Length == 0 ? "section" : slug;
    }
}
