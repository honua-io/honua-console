using Bunit;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;

namespace Honua.Console.Shell.Tests;

public sealed class StudioFormBuilderAttachmentTests
{
    [Theory]
    [InlineData("palette")]
    [InlineData("drag into a section")]
    [InlineData("drag onto a field")]
    [InlineData("type change")]
    [InlineData("duplicate")]
    public void AddingAnAttachmentField_LeavesAFormThatAcceptsAttachments(string way)
    {
        var editor = EditorThatRefusesAttachments();
        editor.Fields[0].Group = "Site";
        if (way == "duplicate")
        {
            editor.Fields.Add(Photo());
        }

        using var ctx = FormBuilderTestHarness.CreateContext(editor);
        var page = FormBuilderTestHarness.OpenForm(ctx);

        AddAttachmentField(page, way);

        AssertAcceptsAttachments(editor);
    }

    [Fact]
    public void TheInspectionTemplate_LeavesAFormThatAcceptsAttachments()
    {
        var editor = EditorThatRefusesAttachments();
        editor.Fields.Clear();
        using var ctx = FormBuilderTestHarness.CreateContext(editor);

        FormBuilderTestHarness.OpenForm(ctx).Find("[data-sfb-quickstart='template']").Click();

        AssertAcceptsAttachments(editor);
    }

    [Fact]
    public void AddingAnotherField_LeavesTheAttachmentSettingsAlone()
    {
        var editor = EditorThatRefusesAttachments();
        using var ctx = FormBuilderTestHarness.CreateContext(editor);

        FormBuilderTestHarness.OpenForm(ctx).Find("[data-preset-id='toggle']").Click();

        Assert.False(editor.AttachmentsEnabled);
        Assert.False(editor.AllowAttachments);
    }

    [Theory]
    [InlineData("attachment", "Attachments enabled")]
    [InlineData("attachment", "Allow attachments")]
    [InlineData("media", "Attachments enabled")]
    public void AnAttachmentFieldInAFormThatRefusesAttachments_BlocksPublishingButNotSaving(string type, string settingTurnedOff)
    {
        var editor = FormBuilderTestHarness.ReadyEditor();
        var photo = Photo();
        photo.Type = type;
        editor.Fields.Add(photo);
        editor.AttachmentsEnabled = true;
        editor.AllowAttachments = true;
        Assert.DoesNotContain(StudioFormPublishEvaluator.Evaluate(editor).UnmetRequirements, message => message.Contains("attachments", StringComparison.Ordinal));

        editor.AttachmentsEnabled = settingTurnedOff != "Attachments enabled";
        editor.AllowAttachments = settingTurnedOff != "Allow attachments";

        Assert.Contains(StudioFormPublishEvaluator.Evaluate(editor).UnmetRequirements, message => message.Contains($"Turn on '{settingTurnedOff}'", StringComparison.Ordinal));
        using var ctx = FormBuilderTestHarness.CreateContext(editor);
        var page = FormBuilderTestHarness.OpenForm(ctx);
        Assert.False(FormBuilderTestHarness.FindButton(page, "Save draft").HasAttribute("disabled"));
    }

    private static void AddAttachmentField(IRenderedComponent<StudioFormBuilderPage> page, string way)
    {
        switch (way)
        {
            case "palette":
                page.Find("[data-preset-id='photo']").Click();
                break;
            case "drag into a section":
                page.Find("[data-preset-id='photo']").DragStart();
                page.Find("[data-sfb-section='Site']").Drop();
                break;
            case "drag onto a field":
                page.Find("[data-preset-id='photo']").DragStart();
                page.Find("[data-canvas-field-index='0']").Drop();
                break;
            case "type change":
                page.Find("[data-canvas-field-index='0']").Click();
                page.Find("[data-sfb-prop='type']").Change("attachment");
                break;
            default:
                page.Find("[data-canvas-field-index='1'] [data-sfb-action='duplicate']").Click();
                break;
        }
    }

    private static void AssertAcceptsAttachments(StudioFormEditorState editor)
    {
        var saved = StudioFormPackageMapper.ToDocument(editor);
        Assert.Contains(saved.Fields, field => field.Type == "attachment");
        Assert.True(saved.AttachmentPolicy.Enabled);
        Assert.True(saved.SubmitPolicy.AllowAttachments);
    }

    private static StudioFormEditorState EditorThatRefusesAttachments()
    {
        var editor = FormBuilderTestHarness.ReadyEditor();
        editor.AttachmentsEnabled = false;
        editor.AllowAttachments = false;
        return editor;
    }

    private static StudioFormFieldEditor Photo() => new() { FieldId = "site_photo", Label = "Site photo", Type = "attachment" };
}
