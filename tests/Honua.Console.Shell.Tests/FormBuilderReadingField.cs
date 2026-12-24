using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;

namespace Honua.Console.Shell.Tests;

// A form with the field "reading" next to the one that every test form has.
internal static class FormBuilderReadingField
{
    public static StudioFormEditorState EditorWith(StudioFormFieldEditor field)
    {
        var editor = FormBuilderTestHarness.ReadyEditor();
        field.FieldId = "reading";
        field.Label = "Reading";
        field.TargetField = "reading";
        editor.Fields.Add(field);
        return editor;
    }

    public static HonuaFormFieldDefinition SavedField(StudioFormEditorState editor) =>
        StudioFormPackageMapper.ToDocument(editor).Fields.Single(field => field.FieldId == "reading");

    public static IRenderedComponent<StudioFormBuilderPage> OpenField(BunitContext ctx)
    {
        var page = FormBuilderTestHarness.OpenForm(ctx);
        page.Find("[data-canvas-field-index='1']").Click();
        return page;
    }
}
