using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;

namespace Honua.Console.Shell.Tests;

public sealed class StudioFormBuilderSectionRuleTests
{
    private const string AssetRule = "asset_id equals A-1";
    private const string OwnRule = "condition notEquals good";

    [Fact]
    public void ASectionRule_KeepsTheRuleOfAFieldAndIsClearedWithoutIt()
    {
        var editor = Inspection();
        using var ctx = FormBuilderTestHarness.CreateContext(editor);
        var page = FormBuilderTestHarness.OpenForm(ctx);

        SetSectionRule(page, "Inspection");
        Assert.Equal([AssetRule, OwnRule], SavedRules(editor, "condition", "repair_notes"));

        page.Find("[data-sfb-logic-field]").Change(string.Empty);
        Assert.Equal([null, OwnRule], SavedRules(editor, "condition", "repair_notes"));
    }

    [Fact]
    public void ASavedSectionRule_IsShownAndEditedAfterReopening()
    {
        var editor = Inspection();
        using (var ctx = FormBuilderTestHarness.CreateContext(editor))
        {
            SetSectionRule(FormBuilderTestHarness.OpenForm(ctx), "Inspection");
        }

        var reopened = Reload(editor);
        using var reopenedContext = FormBuilderTestHarness.CreateContext(reopened);
        var page = FormBuilderTestHarness.OpenForm(reopenedContext);
        SelectSection(page, "Inspection");

        Assert.Equal("asset_id", page.Find("[data-sfb-logic-field]").GetAttribute("value"));
        var state = page.Find("[data-sfb-section-rule-state]").TextContent;
        Assert.Contains("applies to 1 of 2 fields", state, StringComparison.Ordinal);
        Assert.Contains("Keeps its own rule: Repair notes", state, StringComparison.Ordinal);

        page.Find("[data-sfb-logic-field]").Change(string.Empty);
        Assert.Equal([null, OwnRule], SavedRules(reopened, "condition", "repair_notes"));
    }

    [Fact]
    public void FieldRulesAlone_AreNotShownAsASectionRule()
    {
        var editor = Inspection();
        editor.Fields[1].VisibilityDependsOn = "asset_id";
        editor.Fields[1].VisibilityValue = "A-1";
        using var ctx = FormBuilderTestHarness.CreateContext(editor);
        var page = FormBuilderTestHarness.OpenForm(ctx);

        SelectSection(page, "Inspection");

        Assert.True(page.Find("[data-sfb-logic-field]").HasAttribute("disabled"));
        Assert.Contains("Keeps its own rule: Condition, Repair notes", page.Find("[data-sfb-section-rule-state]").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void AFieldAddedToASectionWithARule_FollowsIt()
    {
        var editor = Inspection();
        using var ctx = FormBuilderTestHarness.CreateContext(editor);
        var page = FormBuilderTestHarness.OpenForm(ctx);
        SetSectionRule(page, "Inspection");

        page.Find("[data-sfb-section='Inspection'] .sfb-section-add-btn").Click();
        var added = editor.Fields[^1].FieldId;
        Assert.Equal([AssetRule], SavedRules(editor, added));

        SelectSection(page, "Inspection");
        page.Find("[data-sfb-logic-field]").Change(string.Empty);
        Assert.Equal([null], SavedRules(editor, added));
    }

    [Fact]
    public void EditingTheRuleOfAField_MakesItItsOwn()
    {
        var editor = Inspection();
        using var ctx = FormBuilderTestHarness.CreateContext(editor);
        var page = FormBuilderTestHarness.OpenForm(ctx);
        page.Find("[data-sfb-section='Inspection'] .sfb-section-add-btn").Click();
        var edited = editor.Fields[^1].FieldId;
        SetSectionRule(page, "Inspection");

        page.Find($"[data-canvas-field-id='{edited}']").Click();
        page.Find("[data-inspector-tab='logic']").Click();
        Assert.NotNull(page.Find("[data-sfb-follows-section]"));
        page.Find("[data-sfb-logic-value]").Change("B-2");
        SelectSection(page, "Inspection");
        page.Find("[data-sfb-logic-field]").Change(string.Empty);

        Assert.Equal([null, "asset_id equals B-2"], SavedRules(editor, "condition", edited));
    }

    [Fact]
    public void AFieldWhoseSavedRuleChangedElsewhere_HasARuleOfItsOwn()
    {
        var editor = Inspection();
        using (var ctx = FormBuilderTestHarness.CreateContext(editor))
        {
            SetSectionRule(FormBuilderTestHarness.OpenForm(ctx), "Inspection");
        }

        var saved = StudioFormPackageMapper.ToDocument(editor);
        var changed = saved.Fields.Select(field => field.FieldId == "condition"
            ? field with { Visibility = field.Visibility! with { Operator = "notEquals" } }
            : field);

        var reopened = Load(saved with { Fields = changed.ToArray() });

        Assert.Null(StudioFormSectionRule.Of(reopened.Fields, "Inspection"));
    }

    [Fact]
    public void AFieldWhoseRuleWasCleared_StaysVisibleWhenTheSectionRuleIsEdited()
    {
        var editor = Inspection();
        using var ctx = FormBuilderTestHarness.CreateContext(editor);
        var page = FormBuilderTestHarness.OpenForm(ctx);
        page.Find("[data-sfb-section='Inspection'] .sfb-section-add-btn").Click();
        var cleared = editor.Fields[^1].FieldId;
        SetSectionRule(page, "Inspection");
        page.Find($"[data-canvas-field-id='{cleared}']").Click();
        page.Find("[data-inspector-tab='logic']").Click();
        page.Find("[data-sfb-logic-field]").Change(string.Empty);

        SelectSection(page, "Inspection");
        page.Find("[data-sfb-logic-value]").Change("B-2");

        Assert.Equal(["asset_id equals B-2", null], SavedRules(editor, "condition", cleared));
    }

    [Fact]
    public void ARenamedSection_KeepsItsRule()
    {
        var editor = Inspection();
        using var ctx = FormBuilderTestHarness.CreateContext(editor);
        var page = FormBuilderTestHarness.OpenForm(ctx);
        SetSectionRule(page, "Inspection");

        page.Find("[data-sfb-section-title]").Change("Checks");

        Assert.NotNull(StudioFormSectionRule.Of(Reload(editor).Fields, "Checks"));
        SelectSection(page, "Checks");
        page.Find("[data-sfb-logic-field]").Change(string.Empty);
        Assert.Equal([null, OwnRule], SavedRules(editor, "condition", "repair_notes"));
    }

    [Theory]
    [InlineData("drag")]
    [InlineData("remove section")]
    [InlineData("merge sections")]
    public void AFieldThatLeavesItsSection_KeepsTheRuleAsItsOwn(string way)
    {
        var editor = Inspection();
        using var ctx = FormBuilderTestHarness.CreateContext(editor);
        var page = FormBuilderTestHarness.OpenForm(ctx);
        SetSectionRule(page, "Inspection");

        switch (way)
        {
            case "drag":
                page.Find("[data-canvas-field-id='condition']").DragStart();
                page.Find("[data-sfb-section='Site']").Drop();
                break;
            case "remove section":
                FormBuilderTestHarness.FindButton(page, "Remove section grouping").Click();
                break;
            default:
                page.Find("[data-sfb-section-title]").Change("Site");
                break;
        }

        Assert.Equal([AssetRule, OwnRule], SavedRules(editor, "condition", "repair_notes"));
        Assert.All(Reload(editor).Fields, field => Assert.Empty(field.FollowedSection));
    }

    private static StudioFormEditorState Inspection()
    {
        var editor = FormBuilderTestHarness.ReadyEditor();
        editor.Fields[0].Group = "Site";
        editor.Fields.Add(new StudioFormFieldEditor { FieldId = "condition", Label = "Condition", TargetField = "condition", Group = "Inspection" });
        editor.Fields.Add(new StudioFormFieldEditor
        {
            FieldId = "repair_notes",
            Label = "Repair notes",
            TargetField = "repair_notes",
            Group = "Inspection",
            VisibilityDependsOn = "condition",
            VisibilityOperator = "notEquals",
            VisibilityValue = "good"
        });
        return editor;
    }

    private static void SetSectionRule(IRenderedComponent<StudioFormBuilderPage> page, string section)
    {
        SelectSection(page, section);
        page.Find("[data-sfb-logic-field]").Change("asset_id");
        page.Find("[data-sfb-logic-value]").Change("A-1");
    }

    private static void SelectSection(IRenderedComponent<StudioFormBuilderPage> page, string name) =>
        page.Find($"[data-sfb-section='{name}'] .sfb-section-header").Click();

    private static string?[] SavedRules(StudioFormEditorState editor, params string[] fieldIds)
    {
        var saved = StudioFormPackageMapper.ToDocument(editor).Fields;
        return fieldIds
            .Select(id => saved.Single(field => field.FieldId == id).Visibility)
            .Select(rule => rule is null ? null : $"{rule.DependsOnFieldId} {rule.Operator} {rule.Value}")
            .ToArray();
    }

    private static StudioFormEditorState Reload(StudioFormEditorState editor) => Load(StudioFormPackageMapper.ToDocument(editor));

    private static StudioFormEditorState Load(HonuaFormPackageDocument document) =>
        StudioFormPackageMapper.ToEditorState(new HonuaFormPackageVersion
        {
            FormId = "form-1",
            Version = 1,
            Status = HonuaFormPackageStatus.Draft,
            Package = document
        });
}
