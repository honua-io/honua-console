using System.Text.Json;
using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;

namespace Honua.Console.Shell.Tests;

public sealed class StudioFormBuilderFieldTypeTests
{
    // The attribute types of honua-server with the form field types its publish check accepts for them.
    private static readonly Dictionary<string, string[]> AcceptedFieldTypes = new()
    {
        ["Unknown"] = [],
        ["String"] = ["text", "string", "email", "barcode", "choice"],
        ["Integer"] = ["integer", "int"],
        ["BigInteger"] = ["integer", "int"],
        ["Double"] = ["number", "decimal", "double"],
        ["Float"] = ["number", "decimal", "double"],
        ["Decimal"] = ["number", "decimal", "double"],
        ["Boolean"] = ["boolean", "bool"],
        ["DateTime"] = ["date", "datetime"],
        ["Date"] = ["date"],
        ["TimestampOffset"] = ["datetime"],
        ["Time"] = [],
        ["Json"] = ["json"],
        ["Binary"] = [],
        ["Uuid"] = ["uuid", "guid"],
        ["Geometry"] = [],
        ["Geography"] = []
    };

    public static TheoryData<string> AttributeTypes => new(AcceptedFieldTypes.Keys);

    [Theory]
    [MemberData(nameof(AttributeTypes))]
    public void ALayerField_GetsAFieldTypeTheServerAccepts(string attributeType)
    {
        AssertAccepted(attributeType, Added(new ConsoleLayerField { Name = "column", Type = attributeType }));
    }

    [Theory]
    [MemberData(nameof(AttributeTypes))]
    public void ALayerFieldWithCodedValues_GetsAFieldTypeTheServerAccepts(string attributeType)
    {
        var column = CodedColumn(attributeType, ("1", "Low"), ("2", "High"));

        var field = Added(column);

        AssertAccepted(attributeType, field);
        if (field is not null)
        {
            Assert.Equal("coded", field.DomainKind);
            Assert.Equal("radio", FormBuilderDesignerCatalog.ResolveEffectiveAppearance(field));
            field.Appearance = string.Empty;
            Assert.Equal("radio", FormBuilderDesignerCatalog.ResolveEffectiveAppearance(field));
            Assert.Contains("radio", FormBuilderDesignerCatalog.AppearanceOptionsFor(field).Select(option => option.Value));
        }
    }

    [Theory]
    [InlineData("esriFieldTypeSmallInteger", "integer")]
    [InlineData("esriFieldTypeInteger", "integer")]
    [InlineData("esriFieldTypeBigInteger", "integer")]
    [InlineData("esriFieldTypeOID", "integer")]
    [InlineData("esriFieldTypeSingle", "number")]
    [InlineData("esriFieldTypeDouble", "number")]
    [InlineData("esriFieldTypeString", "text")]
    [InlineData("esriFieldTypeDate", "date")]
    [InlineData("esriFieldTypeDateOnly", "date")]
    [InlineData("esriFieldTypeTimestampOffset", "datetime")]
    [InlineData("esriFieldTypeGUID", "uuid")]
    [InlineData("esriFieldTypeGlobalID", "uuid")]
    [InlineData("esriFieldTypeTimeOnly", null)]
    [InlineData("esriFieldTypeBlob", null)]
    [InlineData("esriFieldTypeGeometry", null)]
    [InlineData("PointInTimeOfALaterServer", null)]
    [InlineData(null, null)]
    public void AnImportedOrUnknownAttributeType_IsMappedOrLeftOut(string? attributeType, string? fieldType)
    {
        Assert.Equal(fieldType, Added(new ConsoleLayerField { Name = "column", Type = attributeType })?.Type);
    }

    [Fact]
    public void ACodedIntegerAttribute_IsSavedWithNumericCodes()
    {
        var editor = FormBuilderTestHarness.ReadyEditor();
        using var ctx = FormBuilderTestHarness.CreateContext(editor, [CodedColumn("Integer", ("1", "Low"), ("2", "High"))]);
        var page = OpenLayerFields(ctx);

        page.Find("[data-layer-column='column'] button").Click();

        var saved = StudioFormPackageMapper.ToDocument(editor).Fields.Single(field => field.TargetField == "column");
        Assert.Equal("integer", saved.Type);
        Assert.Equal(["1", "2"], saved.Domain!.Choices.Select(choice => choice.Code.GetRawText()));
    }

    [Fact]
    public void AnAttributeNoFormFieldCanFillIn_IsShownButNotAdded()
    {
        var editor = FormBuilderTestHarness.ReadyEditor();
        using var ctx = FormBuilderTestHarness.CreateContext(
            editor,
            [new() { Name = "opens_at", Type = "Time" }, new() { Name = "depth", Type = "Integer" }]);
        var page = OpenLayerFields(ctx);

        Assert.True(page.Find("[data-layer-column='opens_at'] button").HasAttribute("disabled"));
        Assert.NotNull(page.Find("[data-layer-column='opens_at'] [data-sfb-unavailable]"));
        page.Find("[data-sfb-add-all-layer-fields]").Click();

        Assert.Equal(["asset_id", "depth"], editor.Fields.Select(field => field.TargetField));
    }

    [Fact]
    public void SyncingCodedValues_KeepsAnIntegerField()
    {
        var editor = EditorWith(new StudioFormFieldEditor { Type = "integer", DomainKind = "coded", Choices = "1=Low" });
        editor.Fields[1].TargetField = "column";
        using var ctx = FormBuilderTestHarness.CreateContext(editor, [CodedColumn("Integer", ("1", "Low"), ("2", "High"))]);
        var page = OpenField(ctx);

        page.Find("[data-inspector-tab='choices']").Click();
        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-sfb-sync-domain]")), TimeSpan.FromSeconds(5));
        page.Find("[data-sfb-sync-domain]").Click();

        Assert.Equal("integer", editor.Fields[1].Type);
        Assert.Equal("1=Low\n2=High", editor.Fields[1].Choices);
    }

    [Theory]
    [InlineData("integer", "9007199254740993", "9007199254740993")]
    [InlineData("number", "1.50", "1.50")]
    [InlineData("boolean", "true", "true")]
    [InlineData("text", "12", "\"12\"")]
    [InlineData("datetime", "2026-12-01T10:00:00Z", "\"2026-12-01T10:00:00Z\"")]
    [InlineData("uuid", "@uuid", "\"@uuid\"")]
    [InlineData("json", """{"a":1}""", """{"a":1}""")]
    [InlineData("json", "plain words", "\"plain words\"")]
    public void ANewDefaultValue_IsSavedInTheJsonTypeOfTheField(string type, string value, string expected)
    {
        var editor = EditorWith(new StudioFormFieldEditor { Type = type });
        using var ctx = FormBuilderTestHarness.CreateContext(editor);
        var page = OpenField(ctx);

        page.Find("[data-sfb-prop='defaultValue']").Change(value);

        Assert.Equal(expected, SavedField(editor).DefaultValue!.Value.GetRawText());
    }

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

    [Theory]
    [InlineData("integer", "1=Low", "2")]
    [InlineData("boolean", "true=Compliant", "false")]
    [InlineData("choice", "low=Low", "option_2")]
    public void ANewChoice_GetsACodeOfTheFieldType(string type, string choices, string code)
    {
        var editor = EditorWith(new StudioFormFieldEditor { Type = type, DomainKind = "coded", Choices = choices });
        using var ctx = FormBuilderTestHarness.CreateContext(editor);
        var page = OpenField(ctx);

        page.Find("[data-inspector-tab='choices']").Click();
        page.Find("[data-sfb-add-choice]").Click();

        Assert.Equal($"{choices}\n{code}=Option 2", editor.Fields[1].Choices);
    }

    [Fact]
    public void AYesNoField_IsAChoiceInTheXlsFormPreview()
    {
        var (survey, choices) = FormBuilderInspectHelper.BuildXlsFormPreview(EditorWith(new StudioFormFieldEditor { Type = "boolean" }));

        Assert.Equal("select_one reading_list", survey[1].Type);
        Assert.Equal(["true", "false"], choices.Select(choice => choice.Name));
    }

    [Theory]
    [InlineData("integer", "", "ten")]
    [InlineData("integer", "", "1.5")]
    [InlineData("boolean", "", "maybe")]
    [InlineData("integer", "", "@now")]
    [InlineData("uuid", "", "not-a-guid")]
    [InlineData("json", "", "{\"a\":")]
    [InlineData("integer", "low=Low", "")]
    public void AValueTheFieldTypeCannotHold_BlocksPublishingButNotSaving(string type, string choices, string defaultValue)
    {
        var editor = EditorWith(new StudioFormFieldEditor
        {
            Type = type,
            Choices = choices,
            DomainKind = choices.Length > 0 ? "coded" : "none",
            DefaultValue = defaultValue
        });
        Assert.True(StudioFormPublishEvaluator.Evaluate(FormBuilderTestHarness.ReadyEditor()).CanPublish);
        using var ctx = FormBuilderTestHarness.CreateContext(editor);
        var page = OpenField(ctx);
        page.Find("[data-sfb-prop='label']").Change("Reading");

        Assert.Contains("of 'Reading' must be", page.Find("[data-canvas-field-index='1']").TextContent, StringComparison.Ordinal);
        Assert.Contains(StudioFormPublishEvaluator.Evaluate(editor).UnmetRequirements, message => message.Contains("of 'Reading' must be", StringComparison.Ordinal));
        Assert.False(FormBuilderTestHarness.FindButton(page, "Save draft").HasAttribute("disabled"));
    }

    [Theory]
    [InlineData("integer", "number")]
    [InlineData("boolean", "toggle")]
    [InlineData("datetime", "datetime")]
    [InlineData("uuid", "uuid")]
    [InlineData("json", "json")]
    public void TheTypeList_OffersTheTypeWithAnAppearanceOfItsOwn(string type, string appearance)
    {
        var editor = EditorWith(new StudioFormFieldEditor { Type = "text" });
        using var ctx = FormBuilderTestHarness.CreateContext(editor);
        var page = OpenField(ctx);

        Assert.NotNull(page.Find($"[data-sfb-prop='type'] option[value='{type}']"));
        page.Find("[data-sfb-prop='type']").Change(type);

        Assert.Equal(appearance, page.Find("[data-canvas-field-index='1']").GetAttribute("data-field-appearance"));
        Assert.NotNull(page.Find($"[data-sfb-prop='appearance'] option[value='{appearance}']"));
    }

    [Fact]
    public void ATypeTheBuilderDoesNotOffer_StaysSelected()
    {
        using var ctx = FormBuilderTestHarness.CreateContext(EditorWith(new StudioFormFieldEditor { Type = "barcode" }));

        Assert.NotNull(OpenField(ctx).Find("[data-sfb-prop='type'] option[value='barcode']"));
    }

    [Fact]
    public void ChoosingAnAppearanceForCodedIntegers_KeepsTheType()
    {
        var editor = EditorWith(new StudioFormFieldEditor { Type = "integer", DomainKind = "coded", Choices = "1=Low\n2=High" });
        using var ctx = FormBuilderTestHarness.CreateContext(editor);
        var page = OpenField(ctx);

        page.Find("[data-sfb-prop='appearance']").Change("dropdown");

        Assert.Equal("integer", editor.Fields[1].Type);
        Assert.Equal("dropdown", page.Find("[data-canvas-field-index='1']").GetAttribute("data-field-appearance"));
    }

    [Fact]
    public void ARuleOnAYesNoField_ComparesWithABoolean()
    {
        var editor = EditorWith(new StudioFormFieldEditor { Type = "boolean" });
        using var ctx = FormBuilderTestHarness.CreateContext(editor);
        var page = FormBuilderTestHarness.OpenForm(ctx);
        page.Find("[data-canvas-field-index='0']").Click();
        page.Find("[data-inspector-tab='logic']").Click();

        page.Find("[data-sfb-logic-field]").Change("reading");
        page.Find("[data-sfb-logic-value]").Change("true");

        Assert.Equal(JsonValueKind.True, StudioFormPackageMapper.ToDocument(editor).Fields[0].Visibility!.Value!.Value.ValueKind);
    }

    [Fact]
    public void ThePreview_AnswersAYesNoFieldWithTrueOrFalse()
    {
        using var ctx = FormBuilderTestHarness.CreateContext(EditorWith(new StudioFormFieldEditor { Type = "boolean" }));
        var page = FormBuilderTestHarness.OpenForm(ctx);

        page.Find("[data-sfb-open-preview]").Click();

        Assert.Equal(
            ["true", "false"],
            page.FindAll("[data-preview-field='reading'] [data-preview-option]").Select(option => option.GetAttribute("data-preview-option")));
    }

    [Theory]
    [InlineData("integer", "1.5", "Reading must be a whole number")]
    [InlineData("integer", "12", "Validation passed")]
    [InlineData("number", "1.5", "Validation passed")]
    [InlineData("uuid", "not-a-guid", "Reading must be a GUID")]
    [InlineData("uuid", "8d3f7f5e-0000-4000-8000-000000000001", "Validation passed")]
    public void ThePreview_ChecksTheAnswerAgainstTheFieldType(string type, string answer, string result)
    {
        using var ctx = FormBuilderTestHarness.CreateContext(EditorWith(new StudioFormFieldEditor { Type = type }));
        var page = FormBuilderTestHarness.OpenForm(ctx);
        page.Find("[data-sfb-open-preview]").Click();
        page.Find("#pv-asset_id").Input("A-1");

        page.Find("#pv-reading").Input(answer);
        page.Find("[data-preview-submit]").Click();

        Assert.Contains(result, page.Find("[data-preview-submit-result]").TextContent, StringComparison.Ordinal);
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

    private static StudioFormFieldEditor? Added(ConsoleLayerField column) =>
        FormBuilderLayerMapper.FromLayerField(column, null, []);

    private static void AssertAccepted(string attributeType, StudioFormFieldEditor? field)
    {
        var accepted = AcceptedFieldTypes[attributeType];
        if (accepted.Length == 0)
        {
            Assert.Null(field);
            return;
        }

        Assert.Contains(field!.Type, accepted);
        Assert.Contains(field.Type, StudioFormFieldTypes.All);
    }

    private static ConsoleLayerField CodedColumn(string attributeType, params (string Code, string Label)[] values) => new()
    {
        Name = "column",
        Type = attributeType,
        DomainKind = ConsoleDomainKind.CodedValue,
        CodedValues = values.Select(value => new ConsoleCodedValue(value.Code, value.Label)).ToArray()
    };

    private static StudioFormEditorState EditorWith(StudioFormFieldEditor field)
    {
        var editor = FormBuilderTestHarness.ReadyEditor();
        field.FieldId = "reading";
        field.Label = "Reading";
        field.TargetField = "reading";
        editor.Fields.Add(field);
        return editor;
    }

    private static StudioFormEditorState Loaded(HonuaFormFieldDefinition field) =>
        StudioFormPackageMapper.ToEditorState(new HonuaFormPackageVersion
        {
            FormId = "form-1",
            Version = 1,
            Status = HonuaFormPackageStatus.Draft,
            Package = new HonuaFormPackageDocument { FormId = "form-1", Title = "Hydrant inspection", Fields = [field] }
        });

    private static HonuaFormFieldDefinition SavedField(StudioFormEditorState editor) =>
        StudioFormPackageMapper.ToDocument(editor).Fields.Single(field => field.FieldId == "reading");

    private static IRenderedComponent<StudioFormBuilderPage> OpenField(BunitContext ctx)
    {
        var page = FormBuilderTestHarness.OpenForm(ctx);
        page.Find("[data-canvas-field-index='1']").Click();
        return page;
    }

    private static IRenderedComponent<StudioFormBuilderPage> OpenLayerFields(BunitContext ctx)
    {
        var page = FormBuilderTestHarness.OpenForm(ctx);
        page.Find("[data-palette-tab='layer']").Click();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("[data-layer-column]")), TimeSpan.FromSeconds(5));
        return page;
    }
}
