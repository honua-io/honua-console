namespace Honua.Console.Shell.Models;

public enum FormBuilderSelectionKind
{
    Form,
    Section,
    Field
}

public sealed record FormBuilderSelection(
    FormBuilderSelectionKind Kind,
    int FieldIndex = -1,
    string? SectionName = null)
{
    public static FormBuilderSelection ForForm() => new(FormBuilderSelectionKind.Form);

    public static FormBuilderSelection ForSection(string sectionName) =>
        new(FormBuilderSelectionKind.Section, -1, sectionName);

    public static FormBuilderSelection ForField(int fieldIndex) =>
        new(FormBuilderSelectionKind.Field, fieldIndex);
}

public enum FormBuilderPaletteTab
{
    FieldTypes,
    LayerFields
}

public enum FormBuilderInspectorTab
{
    Basics,
    Choices,
    Logic
}

public enum FormBuilderFormSettingsTab
{
    General,
    Offline,
    MediaPrivacy
}

public enum FormBuilderPreviewDevice
{
    Mobile,
    Desktop
}

public enum FormBuilderInspectTab
{
    Json,
    XlsForm
}

public sealed record FormBuilderFieldPreset
{
    public required string Id { get; init; }

    public required string Label { get; init; }

    public required string Subtitle { get; init; }

    public required string Category { get; init; }

    public required string IconKey { get; init; }

    public required string WireType { get; init; }

    public required string Appearance { get; init; }

    public required string DefaultFieldPrefix { get; init; }

    public required string DefaultLabel { get; init; }

    public string DefaultDomainKind { get; init; } = "none";

    public string DefaultChoices { get; init; } = string.Empty;

    public bool DefaultReadOnly { get; init; }

    public string DefaultHint { get; init; } = string.Empty;

    public bool IsSectionPreset => string.Equals(Id, "section", StringComparison.Ordinal);

    public StudioFormFieldEditor CreateField(
        string? sectionName,
        IReadOnlyList<StudioFormFieldEditor> existingFields)
    {
        var fieldId = FormBuilderDesignerCatalog.GenerateUniqueFieldId(DefaultFieldPrefix, existingFields);
        var isAttachment = string.Equals(WireType, "attachment", StringComparison.OrdinalIgnoreCase);

        return new StudioFormFieldEditor
        {
            FieldId = fieldId,
            Label = DefaultLabel,
            Group = sectionName ?? string.Empty,
            Type = WireType,
            TargetField = isAttachment ? string.Empty : fieldId,
            Appearance = Appearance,
            DomainKind = DefaultDomainKind,
            Choices = DefaultChoices,
            ReadOnly = DefaultReadOnly,
            Hint = DefaultHint,
            AttachmentMaxCount = isAttachment ? 3 : null
        };
    }
}

public sealed class FormBuilderChoiceRow
{
    public string Code { get; set; } = string.Empty;

    public string Label { get; set; } = string.Empty;
}

public sealed record FormBuilderRegexPreset
{
    public required string Id { get; init; }

    public required string Label { get; init; }

    public required string Pattern { get; init; }

    public required string DefaultMessage { get; init; }

    public required string Example { get; init; }
}

public sealed record FormBuilderSectionMeta
{
    public string Name { get; set; } = string.Empty;

    public bool Collapsible { get; set; } = true;

    public bool CollapsedByDefault { get; set; }

    public string VisibilityDependsOn { get; set; } = string.Empty;

    public string VisibilityOperator { get; set; } = "equals";

    public string VisibilityValue { get; set; } = string.Empty;
}

public sealed record FormBuilderVisibilitySpec(
    string? DependsOn,
    string? Operator,
    string? Value);

public sealed record FormBuilderXlsSurveyRow
{
    public required string Type { get; init; }

    public string Name { get; init; } = string.Empty;

    public string Label { get; init; } = string.Empty;

    public string Hint { get; init; } = string.Empty;

    public string Required { get; init; } = string.Empty;

    public string Relevant { get; init; } = string.Empty;

    public string Appearance { get; init; } = string.Empty;
}

public sealed record FormBuilderXlsChoiceRow(
    string ListName,
    string Name,
    string Label);

public sealed record FormBuilderPreviewValidationIssue
{
    public required string FieldId { get; init; }

    public required string Label { get; init; }

    public required string Message { get; init; }

    public bool IsWarning { get; init; }

    public static FormBuilderPreviewValidationIssue Error(string fieldId, string label, string message) =>
        new() { FieldId = fieldId, Label = label, Message = message, IsWarning = false };

    public static FormBuilderPreviewValidationIssue Warning(string fieldId, string label, string message) =>
        new() { FieldId = fieldId, Label = label, Message = message, IsWarning = true };
}

public sealed record FormBuilderDynamicDefaultToken(
    string Token,
    string Label,
    string PreviewSample);
