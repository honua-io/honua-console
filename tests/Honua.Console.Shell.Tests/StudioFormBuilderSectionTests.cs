using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;

namespace Honua.Console.Shell.Tests;

public sealed class StudioFormBuilderSectionTests
{
    private const string AddFieldButton = ".sfb-section-add-btn";

    [Fact]
    public void RenamingASection_KeepsItsIdAndLeavesNoEmptySection()
    {
        var editor = SiteAndPhotos();
        using var ctx = FormBuilderTestHarness.CreateContext(editor);
        var page = FormBuilderTestHarness.OpenForm(ctx);

        Rename(page, "Site", "Arrival");

        var saved = StudioFormPackageMapper.ToDocument(editor);
        Assert.Equal(["sec-site", "sec-photo"], saved.Sections.Select(section => section.SectionId));
        Assert.Equal("Arrival", saved.Sections[0].Label);
        Assert.Equal("Seen on arrival", saved.Sections[0].Description);
        Assert.Equal(["condition"], saved.Sections[0].FieldIds);
        Assert.Equal("sec-site", saved.Fields.Single(field => field.FieldId == "condition").SectionId);
    }

    [Fact]
    public void AddingAFieldToARenamedSection_PutsItInThatSection()
    {
        var editor = Load([Section("sec-site", "Site", "condition")], [Field("condition", "sec-site")]);
        using var ctx = FormBuilderTestHarness.CreateContext(editor);
        var page = FormBuilderTestHarness.OpenForm(ctx);

        Rename(page, "Site", "Arrival");
        page.Find($"[data-sfb-section='Arrival'] {AddFieldButton}").Click();

        var section = Assert.Single(StudioFormPackageMapper.ToDocument(editor).Sections);
        Assert.Equal("sec-site", section.SectionId);
        Assert.Equal(2, section.FieldIds.Length);
    }

    [Fact]
    public void RenamingASectionToAnotherSectionsName_MergesThem()
    {
        var editor = SiteAndPhotos();
        using var ctx = FormBuilderTestHarness.CreateContext(editor);
        var page = FormBuilderTestHarness.OpenForm(ctx);

        Rename(page, "Site", "Photos");

        var section = Assert.Single(StudioFormPackageMapper.ToDocument(editor).Sections);
        Assert.Equal("sec-photo", section.SectionId);
        Assert.Equal(["condition", "photo"], section.FieldIds);
    }

    [Fact]
    public void RemovingASection_RemovesItFromTheSavedFormAndKeepsItsFields()
    {
        var editor = SiteAndPhotos();
        using var ctx = FormBuilderTestHarness.CreateContext(editor);
        var page = FormBuilderTestHarness.OpenForm(ctx);

        SelectSection(page, "Site");
        FormBuilderTestHarness.FindButton(page, "Remove section grouping").Click();

        var saved = StudioFormPackageMapper.ToDocument(editor);
        Assert.Equal("sec-photo", Assert.Single(saved.Sections).SectionId);
        Assert.Equal(["condition", "photo"], saved.Fields.Select(field => field.FieldId));
        Assert.Null(saved.Fields[0].SectionId);
    }

    [Fact]
    public void RenamingASectionToTheNameOfARemovedOne_KeepsItsOwnIdAndDescription()
    {
        var editor = SiteAndPhotos();
        using var ctx = FormBuilderTestHarness.CreateContext(editor);
        var page = FormBuilderTestHarness.OpenForm(ctx);

        SelectSection(page, "Site");
        FormBuilderTestHarness.FindButton(page, "Remove section grouping").Click();
        Rename(page, "Photos", "Site");

        AssertOnlyPhotosNamedSite(editor, ["photo"]);
    }

    [Fact]
    public void RenamingASectionToTheNameOfAnEmptiedOne_KeepsItsOwnIdAndDescription()
    {
        var editor = SiteAndPhotos();
        using var ctx = FormBuilderTestHarness.CreateContext(editor);
        var page = FormBuilderTestHarness.OpenForm(ctx);

        DragIntoSection(page, "condition", "Photos");
        Rename(page, "Photos", "Site");

        AssertOnlyPhotosNamedSite(editor, ["condition", "photo"]);
    }

    [Fact]
    public void AFieldDraggedBackIntoASectionThatTookItsOldName_StaysWithTheOtherFields()
    {
        var editor = SiteAndPhotos();
        using var ctx = FormBuilderTestHarness.CreateContext(editor);
        var page = FormBuilderTestHarness.OpenForm(ctx);
        AddSectionWithField(page, "Waiting");

        DragIntoSection(page, "condition", "Waiting");
        Rename(page, "Photos", "Site");
        DragIntoSection(page, "condition", "Site");

        var site = StudioFormPackageMapper.ToDocument(editor).Sections.Single(section => section.Label == "Site");
        Assert.Equal("sec-photo", site.SectionId);
        Assert.Equal(["photo", "condition"], site.FieldIds);
    }

    [Fact]
    public void DraggingAFieldIntoALaterSection_KeepsSectionsContiguousInXlsFormAndCanvas()
    {
        var editor = Load(
            [Section("sec-id", "Identification", "asset_id"), Section("sec-insp", "Inspection", "condition"), Section("sec-ev", "Evidence", "photo")],
            [Field("asset_id", "sec-id"), Field("condition", "sec-insp"), Field("photo", "sec-ev")]);
        using var ctx = FormBuilderTestHarness.CreateContext(editor);
        var page = FormBuilderTestHarness.OpenForm(ctx);

        DragIntoSection(page, "asset_id", "Evidence");

        var (survey, _) = FormBuilderInspectHelper.BuildXlsFormPreview(editor);
        var beginGroups = survey.Where(r => r.Type == "begin_group").Select(r => r.Label).ToArray();
        Assert.Equal(["Inspection", "Evidence"], beginGroups);
        var canvasSections = page.FindAll("[data-sfb-section]").Select(e => e.GetAttribute("data-sfb-section")).ToArray();
        Assert.Equal(beginGroups, canvasSections);
    }

    [Fact]
    public void RenamingAMergedSectionBackToTheFirstName_KeepsOneSection()
    {
        var editor = SiteAndPhotos();
        using var ctx = FormBuilderTestHarness.CreateContext(editor);
        var page = FormBuilderTestHarness.OpenForm(ctx);

        Rename(page, "Site", "Photos");
        Rename(page, "Photos", "Site");

        var section = Assert.Single(StudioFormPackageMapper.ToDocument(editor).Sections);
        Assert.Equal("Site", section.Label);
        Assert.Equal(["condition", "photo"], section.FieldIds);
    }

    [Fact]
    public void NewSectionsWhoseNamesHaveNoLatinLetters_AreSavedSeparately()
    {
        var editor = Load([], [Field("asset_id", null)]);
        using var ctx = FormBuilderTestHarness.CreateContext(editor);
        var page = FormBuilderTestHarness.OpenForm(ctx);

        AddSectionWithField(page, "点検");
        AddSectionWithField(page, "巡回");

        var saved = StudioFormPackageMapper.ToDocument(editor);
        Assert.Equal(["点検", "巡回"], saved.Sections.Select(section => section.Label));
        Assert.Equal(2, saved.Sections.Select(section => section.SectionId).Distinct().Count());
        Assert.All(saved.Sections, section => Assert.Equal(
            section.FieldIds, saved.Fields.Where(field => field.SectionId == section.SectionId).Select(field => field.FieldId)));
        Assert.Equal(["点検", "巡回"], Reload(saved).Fields.Skip(1).Select(field => field.Group));
    }

    [Theory]
    [InlineData("巡回")]
    [InlineData("section")]
    public void ANewSection_DoesNotTakeTheIdOfASavedSection(string newName)
    {
        var editor = Load([Section("section", "点検", "condition")], [Field("condition", "section")]);
        using var ctx = FormBuilderTestHarness.CreateContext(editor);
        var page = FormBuilderTestHarness.OpenForm(ctx);

        AddSectionWithField(page, newName);

        var saved = StudioFormPackageMapper.ToDocument(editor);
        Assert.Equal(["点検", newName], saved.Sections.Select(section => section.Label));
        Assert.Equal("section", saved.Sections[0].SectionId);
        Assert.NotEqual("section", saved.Sections[1].SectionId);
    }

    [Fact]
    public void ClearingASectionDescription_SavesAsNull()
    {
        var editor = SiteAndPhotos();
        using var ctx = FormBuilderTestHarness.CreateContext(editor);
        var page = FormBuilderTestHarness.OpenForm(ctx);

        SelectSection(page, "Site");
        page.Find("[data-sfb-section-desc]").Change("");

        var saved = StudioFormPackageMapper.ToDocument(editor);
        Assert.Null(saved.Sections.Single(section => section.SectionId == "sec-site").Description);
    }

    [Fact]
    public void RenamingASectionIntoAnotherSection_KeepsTheTargetSectionsDescription()
    {
        var editor = Load(
            [Section("sec-site", "Site", "condition") with { Description = "Site notes" },
             Section("sec-photo", "Photos", "photo") with { Description = "Photo notes" }],
            [Field("condition", "sec-site"), Field("photo", "sec-photo")]);
        using var ctx = FormBuilderTestHarness.CreateContext(editor);
        var page = FormBuilderTestHarness.OpenForm(ctx);

        Rename(page, "Site", "Photos");

        var saved = StudioFormPackageMapper.ToDocument(editor);
        Assert.Equal("Photo notes", Assert.Single(saved.Sections).Description);
    }

    [Fact]
    public void RenamingASectionIntoAnEmptySectionWithADescription_KeepsTheEmptySectionsDescription()
    {
        var editor = Load([Section("sec-site", "Site", "condition")], [Field("condition", "sec-site")]);
        using var ctx = FormBuilderTestHarness.CreateContext(editor);
        var page = FormBuilderTestHarness.OpenForm(ctx);

        page.Find("[data-preset-id='section']").Click();
        page.Find("[data-sfb-section-title]").Change("Notes");
        page.Find("[data-sfb-section-desc]").Change("Keep this note");
        Rename(page, "Site", "Notes");

        var saved = StudioFormPackageMapper.ToDocument(editor);
        Assert.Equal("Keep this note", Assert.Single(saved.Sections).Description);
    }

    [Fact]
    public void ASavedEmptySection_IsShownAndCanBeRemoved()
    {
        var editor = Load(
            [Section("sec-old", "Legacy"), Section("arrival", "Arrival", "condition")],
            [Field("condition", "arrival")]);
        using var ctx = FormBuilderTestHarness.CreateContext(editor);
        var page = FormBuilderTestHarness.OpenForm(ctx);

        Assert.NotNull(page.Find("[data-sfb-section='Legacy']"));
        SelectSection(page, "Legacy");
        FormBuilderTestHarness.FindButton(page, "Remove section grouping").Click();

        var saved = StudioFormPackageMapper.ToDocument(editor);
        Assert.Equal(["arrival"], saved.Sections.Select(section => section.SectionId));
    }

    [Fact]
    public void RenamingASectionToARenamedSavedEmptySectionsOldName_PreservesItsDescription()
    {
        var editor = Load(
            [Section("sec-old", "Legacy"), Section("sec-site", "Site", "condition") with { Description = "Site notes" }],
            [Field("condition", "sec-site")]);
        using var ctx = FormBuilderTestHarness.CreateContext(editor);
        var page = FormBuilderTestHarness.OpenForm(ctx);

        Rename(page, "Legacy", "Notes");
        Rename(page, "Site", "Legacy");

        var saved = StudioFormPackageMapper.ToDocument(editor);
        Assert.Equal("Site notes", saved.Sections.Single(section => section.SectionId == "sec-site").Description);
    }

    [Fact]
    public void MergingAFilledSectionIntoAnEmptySection_RemovesTargetFromEmptySections()
    {
        var editor = Load(
            [Section("sec-empty", "Notes"), Section("sec-site", "Site", "condition")],
            [Field("condition", "sec-site")]);
        using var ctx = FormBuilderTestHarness.CreateContext(editor);
        var page = FormBuilderTestHarness.OpenForm(ctx);

        Rename(page, "Site", "Notes");

        Assert.Single(page.FindAll("[data-sfb-section='Notes']"));
        Assert.Equal("Notes", editor.Fields[0].Group);
    }

    [Fact]
    public void AFormWithALeftoverEmptySection_OpensCleanAndSavesEveryField()
    {
        var editor = Load(
            [Section("sec-old", "Site"), Section("arrival", "Arrival", "condition")],
            [Field("condition", "arrival")]);

        Assert.False(StudioFormPackageMapper.HasUnsavedEdits(editor));
        var saved = StudioFormPackageMapper.ToDocument(editor);
        Assert.Equal(["sec-old", "arrival"], saved.Sections.Select(section => section.SectionId));
        Assert.Equal(["condition"], saved.Sections[1].FieldIds);
        Assert.Equal("arrival", Assert.Single(saved.Fields).SectionId);
    }

    [Fact]
    public void AFormWithTwoSectionsOfTheSameId_OpensAndSavesBothWithTheirFields()
    {
        var editor = Load(
            [Section("section", "点検", "condition"), Section("section", "巡回", "photo")],
            [Field("condition", "section"), Field("photo", "section")]);
        using var ctx = FormBuilderTestHarness.CreateContext(editor);
        var page = FormBuilderTestHarness.OpenForm(ctx);
        Assert.NotNull(page.Find("[data-sfb-section='点検']"));
        Assert.NotNull(page.Find("[data-sfb-section='巡回']"));

        var saved = StudioFormPackageMapper.ToDocument(editor);

        Assert.Equal(["点検", "巡回"], saved.Sections.Select(section => section.Label));
        Assert.Equal(["condition"], saved.Sections[0].FieldIds);
        Assert.Equal(["photo"], saved.Sections[1].FieldIds);
        Assert.NotEqual(saved.Sections[0].SectionId, saved.Sections[1].SectionId);
        Assert.Equal(saved.Sections.Select(section => section.SectionId), saved.Fields.Select(field => field.SectionId));
    }

    [Fact]
    public void AnEmptySectionThatSharesAnId_IsKept()
    {
        var saved = StudioFormPackageMapper.ToDocument(Load(
            [Section("section", "点検"), Section("section", "巡回", "photo"), Section("section-2", "写真")],
            [Field("photo", "section")]));

        Assert.Equal(["点検", "巡回", "写真"], saved.Sections.Select(section => section.Label));
        Assert.Equal(["section", "section-3", "section-2"], saved.Sections.Select(section => section.SectionId));
        Assert.Equal("section-3", Assert.Single(saved.Fields).SectionId);
    }

    [Fact]
    public void AFieldWhoseSectionIdDiffersOnlyInCase_StaysInItsSection()
    {
        var saved = StudioFormPackageMapper.ToDocument(Load([Section("site", "Location", "condition")], [Field("condition", "Site")]));

        var section = Assert.Single(saved.Sections);
        Assert.Equal("Location", section.Label);
        Assert.Equal("site", section.SectionId);
        Assert.Equal("site", Assert.Single(saved.Fields).SectionId);
    }

    [Fact]
    public void ASectionWithoutALabel_IsSavedWithTheNameTheBuilderShows()
    {
        var saved = StudioFormPackageMapper.ToDocument(Load(
            [new HonuaFormSectionDefinition { SectionId = "site", FieldIds = ["condition"] }], [Field("condition", "site")]));

        Assert.Equal("site", Assert.Single(saved.Sections).Label);
    }

    private static StudioFormEditorState SiteAndPhotos() => Load(
        [Section("sec-site", "Site", "condition") with { Description = "Seen on arrival" }, Section("sec-photo", "Photos", "photo")],
        [Field("condition", "sec-site"), Field("photo", "sec-photo")]);

    private static void AssertOnlyPhotosNamedSite(StudioFormEditorState editor, string[] fieldIds)
    {
        var section = Assert.Single(StudioFormPackageMapper.ToDocument(editor).Sections);
        Assert.Equal("sec-photo", section.SectionId);
        Assert.Equal("Site", section.Label);
        Assert.Null(section.Description);
        Assert.Equal(fieldIds, section.FieldIds);
    }

    private static void SelectSection(IRenderedComponent<StudioFormBuilderPage> page, string name) =>
        page.Find($"[data-sfb-section='{name}'] .sfb-section-header").Click();

    private static void Rename(IRenderedComponent<StudioFormBuilderPage> page, string name, string newName)
    {
        SelectSection(page, name);
        page.Find("[data-sfb-section-title]").Change(newName);
    }

    private static void DragIntoSection(IRenderedComponent<StudioFormBuilderPage> page, string fieldId, string section)
    {
        page.Find($"[data-canvas-field-id='{fieldId}']").DragStart();
        page.Find($"[data-sfb-section='{section}']").Drop();
    }

    private static void AddSectionWithField(IRenderedComponent<StudioFormBuilderPage> page, string name)
    {
        page.Find("[data-preset-id='section']").Click();
        page.Find("[data-sfb-section-title]").Change(name);
        page.Find($"[data-sfb-section='{name}'] {AddFieldButton}").Click();
    }

    private static HonuaFormSectionDefinition Section(string id, string label, params string[] fieldIds) =>
        new() { SectionId = id, Label = label, FieldIds = fieldIds };

    private static HonuaFormFieldDefinition Field(string id, string? sectionId) =>
        new() { FieldId = id, Label = id, Type = "text", TargetField = id, SectionId = sectionId };

    private static StudioFormEditorState Load(HonuaFormSectionDefinition[] sections, HonuaFormFieldDefinition[] fields) =>
        Reload(new HonuaFormPackageDocument { FormId = "form-1", Title = "Hydrant inspection", Sections = sections, Fields = fields });

    private static StudioFormEditorState Reload(HonuaFormPackageDocument document) =>
        StudioFormPackageMapper.ToEditorState(new HonuaFormPackageVersion
        {
            FormId = "form-1",
            Version = 1,
            Status = HonuaFormPackageStatus.Draft,
            Package = document
        });
}
