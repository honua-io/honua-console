using System.Text.Json;
using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using static Honua.Console.Shell.Tests.FormBuilderReadingField;

namespace Honua.Console.Shell.Tests;

public sealed class StudioFormBuilderTypeChangeTests
{
    [Fact]
    public void ChangingTheTypeOfALoadedField_RewritesItsCodesAndDefaultValue()
    {
        var editor = Loaded(new HonuaFormFieldDefinition
        {
            FieldId = "level",
            Label = "Level",
            Type = "choice",
            DefaultValue = JsonSerializer.SerializeToElement("2"),
            Domain = new HonuaFormFieldDomainDefinition
            {
                Type = "codedValue",
                Choices = [new() { Code = JsonSerializer.SerializeToElement("1"), Label = "Low" }, new() { Code = JsonSerializer.SerializeToElement("2"), Label = "High" }]
            }
        });
        using var ctx = FormBuilderTestHarness.CreateContext(editor);
        var page = FormBuilderTestHarness.OpenForm(ctx);
        page.Find("[data-canvas-field-index='0']").Click();

        page.Find("[data-sfb-prop='type']").Change("integer");

        var saved = Assert.Single(StudioFormPackageMapper.ToDocument(editor).Fields);
        Assert.Equal("2", saved.DefaultValue!.Value.GetRawText());
        Assert.Equal(["1", "2"], saved.Domain!.Choices.Select(choice => choice.Code.GetRawText()));
    }

    [Fact]
    public void AYesNoList_IsReplacedByABooleanAndComesBackWithTheType() =>
        AssertDomainComesBack(new() { Type = "integer", DomainKind = "coded", Choices = "0=No\n1=Yes" }, "boolean", "none");

    [Fact]
    public void ARange_ComesBackWithTheType() =>
        AssertDomainComesBack(new() { Type = "number", DomainKind = "range", RangeMin = "1", RangeMax = "5" }, "choice", "coded");

    [Fact]
    public void AYesNoListWithLabelsOfItsOwn_StaysOnABooleanField() =>
        AssertDomainComesBack(new() { Type = "text", DomainKind = "coded", Choices = "yes=Compliant\nno=Defect" }, "boolean", "coded");

    [Fact]
    public void ChoicesEnteredAfterATypeChange_StayThroughTheNextTypeChange()
    {
        var editor = EditorWith(new StudioFormFieldEditor { Type = "text" });
        using var ctx = FormBuilderTestHarness.CreateContext(editor);
        var page = OpenField(ctx);
        page.Find("[data-sfb-prop='type']").Change("choice");
        editor.Fields[1].Choices = "1=Low\n2=High";

        page.Find("[data-sfb-prop='type']").Change("integer");

        Assert.Equal(["1", "2"], SavedField(editor).Domain!.Choices.Select(choice => choice.Code.GetRawText()));
    }

    [Fact]
    public void AYesNoListHiddenByABoolean_ReturnsWithAnotherType()
    {
        var editor = EditorWith(new StudioFormFieldEditor { Type = "integer", DomainKind = "coded", Choices = "0=No\n1=Yes" });
        using var ctx = FormBuilderTestHarness.CreateContext(editor);
        var page = OpenField(ctx);

        page.Find("[data-sfb-prop='type']").Change("boolean");
        page.Find("[data-sfb-prop='type']").Change("number");

        Assert.Equal(2, SavedField(editor).Domain!.Choices.Length);
    }

    private static void AssertDomainComesBack(StudioFormFieldEditor field, string otherType, string domainKindOfOtherType)
    {
        var (type, domainKind, choices) = (field.Type, field.DomainKind, field.Choices);
        using var ctx = FormBuilderTestHarness.CreateContext(EditorWith(field));
        var page = OpenField(ctx);

        page.Find("[data-sfb-prop='type']").Change(otherType);
        Assert.Equal(domainKindOfOtherType, field.DomainKind);
        page.Find("[data-sfb-prop='type']").Change(type);

        Assert.Equal((type, domainKind, choices), (field.Type, field.DomainKind, field.Choices));
    }

    private static StudioFormEditorState Loaded(HonuaFormFieldDefinition field) =>
        StudioFormPackageMapper.ToEditorState(new HonuaFormPackageVersion
        {
            FormId = "form-1",
            Version = 1,
            Status = HonuaFormPackageStatus.Draft,
            Package = new HonuaFormPackageDocument { FormId = "form-1", Title = "Hydrant inspection", Fields = [field] }
        });
}
