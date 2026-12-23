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

    public static void Rename(StudioFormEditorState state, string oldLabel, string newLabel)
    {
        var savedSections = SavedSections(state);
        var joinsAnotherSection = state.Fields.Any(field => GroupOf(field) == newLabel)
            || savedSections.Any(section => LabelOf(section) == newLabel && !HadFieldsWhenLoaded(state, section));
        foreach (var field in state.Fields.Where(field => GroupOf(field) == oldLabel))
        {
            field.Group = newLabel;
        }

        // The builder now shows one section, so a saved section left without fields must not take any back later.
        RetireSections(state, joinsAnotherSection ? oldLabel : newLabel);
        if (joinsAnotherSection)
        {
            return;
        }

        state.SectionDescriptions.Remove(newLabel);
        foreach (var section in savedSections.Where(section => LabelOf(section) == oldLabel))
        {
            state.RenamedSections[section.SectionId!] = newLabel;
        }
    }

    public static void Remove(StudioFormEditorState state, string label)
    {
        RetireSections(state, label);
        foreach (var field in state.Fields.Where(field => GroupOf(field) == label))
        {
            field.Group = string.Empty;
        }
    }

    private static void RetireSections(StudioFormEditorState state, string label) =>
        state.RemovedSectionIds.UnionWith(
            SavedSections(state).Where(section => LabelOf(section) == label).Select(section => section.SectionId!));

    // The server accepts sections that share an id and compares ids without case; the builder needs one id per section.
    public static HonuaFormPackageDocument WithDistinctSectionIds(HonuaFormPackageDocument document)
    {
        var sections = document.Sections ?? [];
        var usedIds = IdsOf(sections);
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var separated = sections
            .Select(section => (Saved: section, Id: string.IsNullOrWhiteSpace(section.SectionId) || seenIds.Add(section.SectionId)
                ? section.SectionId
                : CreateId(section.SectionId, usedIds)))
            .ToArray();

        return document with
        {
            Sections = separated.Select(section => section.Saved with { SectionId = section.Id }).ToArray(),
            Fields = (document.Fields ?? []).Select(field => field with { SectionId = IdOfSectionHolding(field) }).ToArray()
        };

        string? IdOfSectionHolding(HonuaFormFieldDefinition field) =>
            separated
                .Where(section => string.Equals(section.Saved.SectionId, field.SectionId, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(section => (section.Saved.FieldIds ?? []).Contains(field.FieldId))
                .ThenByDescending(section => section.Saved.SectionId == field.SectionId)
                .Select(section => section.Id)
                .FirstOrDefault() ?? field.SectionId;
    }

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
            FieldIds = FieldIdsOf(fieldsBySection[section.SectionId])
        });
        var added = _idByLabel
            .Where(entry => !_savedLabelById.ContainsKey(entry.Value))
            .Select(entry => new HonuaFormSectionDefinition
            {
                SectionId = entry.Value,
                Label = entry.Key,
                Description = DescriptionOf(entry.Key, savedDescription: null),
                FieldIds = FieldIdsOf(fieldsBySection[entry.Value])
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

    private static string? GroupOf(StudioFormFieldEditor field) => StudioFormPackageMapper.NullIfBlank(field.Group);

    private static string[] FieldIdsOf(IEnumerable<StudioFormFieldEditor> fields) =>
        fields
            .Select(field => StudioFormPackageMapper.NullIfBlank(field.FieldId))
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .ToArray();

    private static bool HadFieldsWhenLoaded(StudioFormEditorState state, HonuaFormSectionDefinition section) =>
        (state.OriginalDocument!.Fields ?? []).Any(field => field.SectionId == section.SectionId);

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
