namespace Honua.Console.Shell.Models;

public static class FormBuilderTemplates
{
    public static StudioFormFieldEditor CloneField(
        StudioFormFieldEditor source,
        IReadOnlyList<StudioFormFieldEditor> existingFields)
    {
        var newId = FormBuilderDesignerCatalog.GenerateUniqueFieldId($"{source.FieldId}_copy", existingFields);
        return new StudioFormFieldEditor
        {
            FieldId = newId,
            Label = string.IsNullOrWhiteSpace(source.Label) ? "Copy" : $"{source.Label} (copy)",
            Group = source.Group,
            OriginalSectionId = source.OriginalSectionId,
            Type = source.Type,
            TargetField = source.IsAttachment ? string.Empty : newId,
            Required = source.Required,
            ReadOnly = source.ReadOnly,
            Hidden = source.Hidden,
            Private = source.Private,
            Hint = source.Hint,
            Placeholder = source.Placeholder,
            DefaultValue = source.DefaultValue,
            Appearance = source.Appearance,
            ConstraintEnforcement = source.ConstraintEnforcement,
            PhotoNamingPattern = source.PhotoNamingPattern,
            DomainKind = source.DomainKind,
            Choices = source.Choices,
            RangeMin = source.RangeMin,
            RangeMax = source.RangeMax,
            ValidationType = source.ValidationType,
            ValidationValue = source.ValidationValue,
            ValidationMessage = source.ValidationMessage,
            VisibilityDependsOn = source.VisibilityDependsOn,
            VisibilityOperator = source.VisibilityOperator,
            VisibilityValue = source.VisibilityValue,
            FollowedSection = source.FollowedSection,
            AttachmentMaxCount = source.AttachmentMaxCount
        };
    }

    public static List<StudioFormFieldEditor> CreateInspectionTemplateFields() =>
    [
        AssetIdTemplate(),
        new() { FieldId = "inspection_date", Label = "Inspection date", Group = "Identification", Type = "date", Appearance = "date", TargetField = "inspection_date", Required = true },
        ConditionTemplate(),
        RepairNotesTemplate(),
        new() { FieldId = "site_photo", Label = "Site photo", Group = "Evidence", Type = "attachment", Appearance = "photo", AttachmentMaxCount = 4, Hint = "Attach up to 4 field photos showing current state" }
    ];

    private static StudioFormFieldEditor AssetIdTemplate() => new()
    {
        FieldId = "asset_id",
        Label = "Asset ID",
        Group = "Identification",
        Type = "text",
        Appearance = "barcode",
        TargetField = "asset_id",
        Required = true,
        Placeholder = "e.g. HYD-0421",
        Hint = "Scan barcode or enter the asset identifier"
    };

    private static StudioFormFieldEditor ConditionTemplate() => new()
    {
        FieldId = "condition",
        Label = "Asset condition",
        Group = "Inspection",
        Type = "choice",
        Appearance = "radio",
        TargetField = "condition",
        Required = true,
        DomainKind = "coded",
        Choices = "good=Good\nneeds-repair=Needs repair\ncritical=Critical"
    };

    private static StudioFormFieldEditor RepairNotesTemplate() => new()
    {
        FieldId = "repair_notes",
        Label = "Repair details",
        Group = "Inspection",
        Type = "text",
        Appearance = "multiline",
        TargetField = "repair_notes",
        Placeholder = "Describe damage, hazards, or parts needed...",
        VisibilityDependsOn = "condition",
        VisibilityOperator = "notEquals",
        VisibilityValue = "good"
    };
}
