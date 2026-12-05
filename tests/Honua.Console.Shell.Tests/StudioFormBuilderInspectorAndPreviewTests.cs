using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Tests;

public sealed class StudioFormBuilderInspectorAndPreviewTests
{
    [Fact]
    public void Inspector_DynamicDefaultsRegexPresetsAndVisualVisibilityRule_CompileCleanlyToDocument()
    {
        var editor = EditorWithConditionField();
        using var ctx = FormBuilderTestHarness.CreateContext(editor);
        var page = FormBuilderTestHarness.OpenForm(ctx);

        page.Find("[data-sfb-prop='hint']").Change("Scan the hydrant collar tag");
        page.Find("[data-sfb-default-token='@current_user']").Click();
        page.Find("[data-inspector-tab='logic']").Click();
        page.Find("[data-sfb-prop='validationType']").Change("regex");
        page.Find("[data-sfb-regex-preset='parcel']").Click();
        page.Find("[data-sfb-logic-field]").Change("condition");
        page.Find("[data-sfb-logic-operator]").Change("equals");
        page.Find("[data-sfb-logic-value]").Change("critical");

        Assert.Contains("If Condition = \"critical\"", page.Find("[data-sfb-logic-summary]").TextContent, StringComparison.Ordinal);

        var mapped = StudioFormPackageMapper.ToDocument(editor).Fields.Single(f => f.FieldId == "asset_id");
        Assert.Equal("Scan the hydrant collar tag", mapped.Hint);
        Assert.Equal("@current_user", mapped.DefaultValue?.GetString());
        Assert.Equal("condition", mapped.Visibility?.DependsOnFieldId);
        Assert.Equal("critical", mapped.Visibility?.Value?.GetString());
        Assert.Contains(mapped.Validation, r => r.Type == "regex");
    }

    [Fact]
    public void Inspector_UiProperties_PersistThroughSaveRoundTrip()
    {
        var editor = FormBuilderTestHarness.ReadyEditor();
        editor.Fields.Add(new StudioFormFieldEditor { FieldId = "site_photo", Label = "Site photo", Type = "attachment" });
        using var ctx = FormBuilderTestHarness.CreateContext(editor);
        var page = FormBuilderTestHarness.OpenForm(ctx);

        page.Find("[data-sfb-prop='placeholder']").Change("HYD-0421");
        page.Find("[data-sfb-prop='appearance']").Change("barcode");
        page.Find("[data-sfb-prop='hidden']").Change(true);
        page.Find("[data-inspector-tab='logic']").Click();
        page.Find("[data-sfb-prop='validationType']").Change("minLength");
        page.Find("[data-sfb-prop='validationValue']").Change("4");
        page.Find("[data-sfb-prop='constraintEnforcement']").Change("soft");

        page.Find("[data-canvas-field-index='1']").Click();
        page.Find("[data-sfb-prop='photoNamingPattern']").Change("{asset_id}_{@now}");

        FormBuilderTestHarness.FindButton(page, "Save draft").Click();
        page.WaitForAssertion(() => Assert.Contains("Saved.", page.Markup, StringComparison.Ordinal), TimeSpan.FromSeconds(5));

        var savedCard = page.Find("[data-canvas-field-index='0']");
        Assert.Equal("barcode", savedCard.GetAttribute("data-field-appearance"));
        Assert.Contains("Hidden", savedCard.TextContent, StringComparison.Ordinal);
        Assert.Equal("{asset_id}_{@now}", page.Find("[data-sfb-prop='photoNamingPattern']").GetAttribute("value"));
    }

    [Fact]
    public void Mapper_FieldUiProperties_RoundTripWithoutPollutingDefaultDocuments()
    {
        var editor = FormBuilderTestHarness.ReadyEditor();
        var defaultDoc = StudioFormPackageMapper.ToDocument(editor);
        Assert.Null(defaultDoc.Metadata);

        editor.Fields[0].Hidden = true;
        editor.Fields[0].Appearance = "multiline";
        editor.Fields[0].Placeholder = "Enter notes";
        editor.Fields[0].ConstraintEnforcement = "soft";
        editor.Fields[0].PhotoNamingPattern = "{asset_id}_{@today}";

        var doc = StudioFormPackageMapper.ToDocument(editor);
        var restored = StudioFormPackageMapper.ToEditorState(new HonuaFormPackageVersion
        {
            FormId = "form-1",
            Version = 2,
            Status = HonuaFormPackageStatus.Draft,
            Package = doc
        });

        var field = Assert.Single(restored.Fields);
        Assert.True(field.Hidden);
        Assert.Equal("multiline", field.Appearance);
        Assert.Equal("Enter notes", field.Placeholder);
        Assert.Equal("soft", field.ConstraintEnforcement);
        Assert.Equal("{asset_id}_{@today}", field.PhotoNamingPattern);
        Assert.False(StudioFormPackageMapper.HasUnsavedEdits(restored));
    }

    [Fact]
    public void Inspector_StructuredChoicesEditor_AddsAndSyncsFromLayerDomain()
    {
        var editor = FormBuilderTestHarness.ReadyEditor();
        editor.Fields[0].Type = "choice";
        editor.Fields[0].DomainKind = "coded";
        editor.Fields[0].Choices = "a=Alpha";
        editor.Fields[0].TargetField = "status_code";

        IReadOnlyList<ConsoleLayerField> columns =
        [
            new()
            {
                Name = "status_code",
                Alias = "Status",
                Type = "esriFieldTypeString",
                DomainKind = ConsoleDomainKind.CodedValue,
                CodedValues = [new ConsoleCodedValue("ok", "Operational"), new ConsoleCodedValue("oob", "Out of Service")]
            }
        ];

        using var ctx = FormBuilderTestHarness.CreateContext(editor, columns);
        var page = FormBuilderTestHarness.OpenForm(ctx);

        page.Find("[data-inspector-tab='choices']").Click();
        Assert.Single(page.FindAll("[data-sfb-choice-row]"));

        page.Find("[data-sfb-add-choice]").Click();
        Assert.Equal(2, page.FindAll("[data-sfb-choice-row]").Count);

        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-sfb-sync-domain]")), TimeSpan.FromSeconds(5));
        page.Find("[data-sfb-sync-domain]").Click();
        Assert.Equal("ok=Operational\noob=Out of Service", editor.Fields[0].Choices);
    }

    [Fact]
    public void PreviewModal_EvaluatesConditionalVisibilityLiveAndValidatesVisibleRequiredFields()
    {
        using var ctx = FormBuilderTestHarness.CreateContext(PreviewEditor());
        var page = FormBuilderTestHarness.OpenForm(ctx);

        page.Find("[data-sfb-open-preview]").Click();
        Assert.Equal("mobile", page.Find("[data-preview-frame]").GetAttribute("data-preview-frame"));

        page.Find("[data-preview-device='desktop']").Click();
        Assert.Equal("desktop", page.Find("[data-preview-frame]").GetAttribute("data-preview-frame"));
        Assert.Equal("field.inspector@honua.io", page.Find("#pv-collector").GetAttribute("value"));
        Assert.Empty(page.FindAll("[data-preview-field='damage_notes']"));

        page.Find("#pv-condition").Change("good");
        page.Find("[data-preview-submit]").Click();
        Assert.Contains("Validation passed", page.Find("[data-preview-submit-result]").TextContent, StringComparison.Ordinal);

        page.Find("#pv-condition").Change("damaged");
        Assert.NotEmpty(page.FindAll("[data-preview-field='damage_notes']"));
        page.Find("[data-preview-submit]").Click();
        Assert.Contains("Damage details is required.", page.Find("[data-preview-submit-result]").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void InspectModal_ShowsFormPackageJsonAndXlsFormPreview()
    {
        var editor = FormBuilderTestHarness.ReadyEditor();
        editor.Fields[0].Group = "Identification";
        using var ctx = FormBuilderTestHarness.CreateContext(editor);
        var page = FormBuilderTestHarness.OpenForm(ctx);

        page.Find("[data-sfb-open-inspect]").Click();
        var json = page.Find("[data-sfb-inspect-json]").TextContent;
        Assert.Contains("\"schemaVersion\": \"honua.form-package.v1\"", json, StringComparison.Ordinal);
        Assert.Contains("\"fieldId\": \"asset_id\"", json, StringComparison.Ordinal);

        page.Find("[data-inspect-tab='xlsform']").Click();
        var xls = page.Find("[data-sfb-inspect-xlsform]").TextContent;
        Assert.Contains("begin_group", xls, StringComparison.Ordinal);
        Assert.Contains("Identification", xls, StringComparison.Ordinal);
    }

    [Fact]
    public void SectionInspector_RenamesSectionAndPersistsSectionDescription()
    {
        var editor = FormBuilderTestHarness.ReadyEditor();
        editor.Fields[0].Group = "General";
        using var ctx = FormBuilderTestHarness.CreateContext(editor);
        var page = FormBuilderTestHarness.OpenForm(ctx);

        page.Find("[data-sfb-section='General'] .sfb-section-header").Click();
        Assert.NotNull(page.Find("[data-sfb-section-inspector]"));
        page.Find("[data-sfb-section-title]").Change("Asset Identity");
        page.Find("[data-sfb-section-desc]").Change("Core asset metadata collected at arrival.");

        var section = Assert.Single(StudioFormPackageMapper.ToDocument(editor).Sections);
        Assert.Equal("Asset Identity", section.Label);
        Assert.Equal("Core asset metadata collected at arrival.", section.Description);
    }

    private static StudioFormEditorState EditorWithConditionField()
    {
        var editor = FormBuilderTestHarness.ReadyEditor();
        editor.Fields.Add(new StudioFormFieldEditor
        {
            FieldId = "condition",
            Label = "Condition",
            Type = "choice",
            DomainKind = "coded",
            Choices = "good=Good\ncritical=Critical"
        });
        return editor;
    }

    private static StudioFormEditorState PreviewEditor()
    {
        var editor = FormBuilderTestHarness.ReadyEditor();
        editor.Fields.Clear();
        editor.Fields.Add(new StudioFormFieldEditor
        {
            FieldId = "condition",
            Label = "Condition",
            Type = "choice",
            Appearance = "dropdown",
            DomainKind = "coded",
            Choices = "good=Good\ndamaged=Damaged",
            Required = true
        });
        editor.Fields.Add(new StudioFormFieldEditor
        {
            FieldId = "damage_notes",
            Label = "Damage details",
            Type = "text",
            Required = true,
            VisibilityDependsOn = "condition",
            VisibilityOperator = "equals",
            VisibilityValue = "damaged"
        });
        editor.Fields.Add(new StudioFormFieldEditor
        {
            FieldId = "collector",
            Label = "Collector",
            Type = "text",
            DefaultValue = "@current_user"
        });
        return editor;
    }
}
