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
    private readonly HashSet<string> _usedIds;

    public StudioFormSectionLayout(StudioFormEditorState state)
    {
        _state = state;
        _savedSections = SavedSections(state);
        _savedLabelById = _savedSections.ToDictionary(section => section.SectionId!, LabelOf, StringComparer.Ordinal);
        _usedIds = _savedLabelById.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var section in _savedSections)
        {
            _idByLabel.TryAdd(LabelOf(section), section.SectionId!);
        }

        foreach (var label in state.Fields.Select(GroupOf).OfType<string>().Where(label => !_idByLabel.ContainsKey(label)).Distinct().ToArray())
        {
            _idByLabel.Add(label, CreateId(label));
        }
    }

    public static void Rename(StudioFormEditorState state, string oldLabel, string newLabel)
    {
        var savedSections = SavedSections(state);
        var joinsAnotherSection = savedSections.Any(section => LabelOf(section) == newLabel)
            || state.Fields.Any(field => GroupOf(field) == newLabel);
        foreach (var field in state.Fields.Where(field => GroupOf(field) == oldLabel))
        {
            field.Group = newLabel;
        }

        if (joinsAnotherSection)
        {
            return;
        }

        foreach (var section in savedSections.Where(section => LabelOf(section) == oldLabel))
        {
            state.RenamedSections[section.SectionId!] = newLabel;
        }
    }

    // Sections can share an id in a saved form; the section that lists the field is then the one it belongs to.
    public static string LabelFor(HonuaFormFieldDefinition field, IReadOnlyList<HonuaFormSectionDefinition> sections)
    {
        if (string.IsNullOrWhiteSpace(field.SectionId))
        {
            return string.Empty;
        }

        var candidates = sections.Where(section => section.SectionId == field.SectionId).ToArray();
        var match = candidates.FirstOrDefault(section => (section.FieldIds ?? []).Contains(field.FieldId)) ?? candidates.FirstOrDefault();
        return match is null ? field.SectionId : LabelOf(match);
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
            .Where(section => fieldsBySection.Contains(section.SectionId) || !HadFieldsWhenLoaded(section))
            .Select(section => section with
            {
                Description = DescriptionOf(section),
                FieldIds = FieldIdsOf(fieldsBySection[section.SectionId])
            });
        var added = _idByLabel
            .Where(entry => !_savedLabelById.ContainsKey(entry.Value))
            .Select(entry => new HonuaFormSectionDefinition
            {
                SectionId = entry.Value,
                Label = entry.Key,
                Description = FormBuilderMetadataCodec.ResolveSectionDescription(entry.Key, null, _state.SectionDescriptions),
                FieldIds = FieldIdsOf(fieldsBySection[entry.Value])
            });
        return [.. kept, .. added];
    }

    private static HonuaFormSectionDefinition[] SavedSections(StudioFormEditorState state) =>
        (state.OriginalDocument?.Sections ?? [])
            .Where(section => !string.IsNullOrWhiteSpace(section.SectionId))
            .DistinctBy(section => section.SectionId, StringComparer.Ordinal)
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

    private bool HadFieldsWhenLoaded(HonuaFormSectionDefinition section) =>
        (_state.OriginalDocument!.Fields ?? []).Any(field => field.SectionId == section.SectionId);

    // Descriptions are edited by name, so an edit cannot be matched to one of several sections with that name.
    private string? DescriptionOf(HonuaFormSectionDefinition section) =>
        _savedLabelById.Values.Count(label => label == LabelOf(section)) == 1
            ? FormBuilderMetadataCodec.ResolveSectionDescription(LabelOf(section), section.Description, _state.SectionDescriptions)
            : section.Description;

    private string CreateId(string label)
    {
        var slug = Slug(label);
        var id = slug;
        for (var suffix = 2; !_usedIds.Add(id); suffix++)
        {
            id = $"{slug}-{suffix.ToString(CultureInfo.InvariantCulture)}";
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
