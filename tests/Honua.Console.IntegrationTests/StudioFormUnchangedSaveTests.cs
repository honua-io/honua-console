using System.Text.Json.Nodes;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using static Honua.Console.IntegrationTests.StudioFormRoundTrip;

namespace Honua.Console.IntegrationTests;

public sealed class StudioFormUnchangedSaveTests
{
    private const string FieldSettingsKey = "honua.formBuilder.fieldUi";

    private const string StoredFieldSettings =
        """{ "species": { "placeholder": "Oak", "addedByALaterConsole": 1 }, "removed_field": { "hidden": true } }""";

    [Fact]
    public async Task ARepeatGroup_KeepsItsSettings()
    {
        var saved = await LoadAndSaveAsync(Form());

        var trees = saved["sections"]!.AsArray().Single(section => (string?)section!["sectionId"] == "trees")!;
        Assert.True((bool?)trees["repeatable"]);
        Assert.Equal(1, (int?)trees["minInstances"]);
        Assert.Equal(25, (int?)trees["maxInstances"]);
    }

    [Fact]
    public async Task ACompleteForm_IsSavedAsItWasLoaded() => await AssertSavedAsLoadedAsync(Form());

    [Fact]
    public async Task PropertiesTheConsoleDoesNotKnow_AreSavedAsTheyWereLoaded()
    {
        var form = Form();
        AddUnknownProperties(form, typeof(HonuaFormPackageDocument));

        await AssertSavedAsLoadedAsync(form);
    }

    [Fact]
    public void TheCompleteForm_UsesEveryPropertyOfTheContract()
    {
        var used = new HashSet<string>();
        var known = new HashSet<string>();
        Visit(Form(), typeof(HonuaFormPackageDocument), (node, type) =>
        {
            known.UnionWith(PropertiesOf(type).Select(property => $"{type.Name}.{property.Name}"));
            used.UnionWith(node.Select(property => $"{type.Name}.{property.Key}"));
        });

        Assert.Empty(known.Except(used));
    }

    [Theory]
    [InlineData("species", "domain", """{ "type": "lookup", "choices": [] }""")]
    [InlineData("species", "domain", """{ "type": "lookup", "choices": [ { "code": "oak", "label": "Oak" } ], "min": 1 }""")]
    [InlineData("height", "domain", """{ "type": "interval", "choices": [], "max": 9 }""")]
    [InlineData("height", "validation", """[ { "ruleId": "no-type", "message": "Check the height" } ]""")]
    [InlineData("height", "visibility", """{ "operator": "isNotEmpty" }""")]
    [InlineData("height", "visibility", """{ "dependsOnFieldId": "species" }""")]
    [InlineData("height", "visibility", """{ "dependsOnFieldId": "species", "operator": "isEmpty", "value": "x" }""")]
    [InlineData("photo", "targetField", "\"photo_url\"")]
    public async Task ASettingTheBuilderCannotShow_IsSavedAsItWasLoaded(string fieldId, string property, string value)
    {
        var form = Form();
        FieldOf(form, fieldId)[property] = JsonNode.Parse(value);

        await AssertSavedAsLoadedAsync(form);
    }

    [Theory]
    [InlineData("""[ { "fieldId": "photo", "maxCount": 2, "required": false } ]""")]
    [InlineData("""[ { "fieldId": "height", "maxCount": 2, "required": true } ]""")]
    [InlineData("[]")]
    public async Task AttachmentRulesThatDifferFromTheirFields_AreSavedAsTheyWereLoaded(string rules)
    {
        var form = Form();
        form["attachmentPolicy"]!["fields"] = JsonNode.Parse(rules);
        foreach (var rule in form["attachmentPolicy"]!["fields"]!.AsArray())
        {
            rule!["allowedContentTypes"] = new JsonArray("image/png");
        }

        await AssertSavedAsLoadedAsync(form);
    }

    [Fact]
    public async Task ARenamedField_KeepsTheSettingsTheBuilderDoesNotShow()
    {
        var saved = await LoadAndSaveAsync(Form(), state =>
        {
            var height = state.Fields.Single(field => field.FieldId == "height");
            height.FieldId = "tree_height";
            height.Label = "Tree height";
        });

        var renamed = FieldOf(saved, "tree_height");
        Assert.Equal("Tree height", (string?)renamed["label"]);
        Assert.Equal("${species} != ''", (string?)renamed["relevanceExpression"]);
        Assert.Equal(". > 0", (string?)renamed["constraintExpression"]);
    }

    [Fact]
    public async Task ANewFieldThatTakesTheIdOfARenamedField_StartsWithoutItsSettings()
    {
        var saved = await LoadAndSaveAsync(Form(), state =>
        {
            state.Fields.Single(field => field.FieldId == "height").FieldId = "tree_height";
            state.Fields.Add(new StudioFormFieldEditor { FieldId = "height", Label = "Height class", TargetField = "height_class", Group = "Trees" });
        });

        Assert.Null((string?)FieldOf(saved, "height")["constraintExpression"]);
        Assert.Equal(". > 0", (string?)FieldOf(saved, "tree_height")["constraintExpression"]);
    }

    [Fact]
    public async Task AnEditedRule_ChangesOnlyWhatWasEdited()
    {
        var form = Form();
        AddUnknownProperties(form, typeof(HonuaFormPackageDocument));

        var saved = await LoadAndSaveAsync(form, state =>
        {
            state.Fields.Single(field => field.FieldId == "height").RangeMax = "90";
            state.Fields.Single(field => field.FieldId == "species").VisibilityValue = "P-9";
        });

        FieldOf(form, "height")["domain"]!["max"] = 90;
        FieldOf(form, "species")["visibility"]!["value"] = "P-9";
        Assert.Equal(Normalized(form), Normalized(saved));
    }

    [Theory]
    [InlineData("attachmentPolicy", "enabled")]
    [InlineData("submitPolicy", "allowAttachments")]
    public async Task AFormThatRefusesItsOwnAttachments_IsSavedAsItWasLoaded(string policy, string setting)
    {
        var form = Form();
        form[policy]![setting] = false;

        await AssertSavedAsLoadedAsync(form);
    }

    [Fact]
    public async Task ValuesOfAnotherJsonTypeThanTheirField_AreSavedAsTheyWereLoaded()
    {
        var form = Form();
        var height = FieldOf(form, "height");
        height["type"] = "integer";
        height["defaultValue"] = "12";
        height["domain"] = JsonNode.Parse("""{ "type": "codedValue", "choices": [ { "code": "1", "label": "Low" }, { "code": 2, "label": "High" } ] }""");

        await AssertSavedAsLoadedAsync(form);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{ "species": { "hidden": "yes" }, "height": 5, "photo": {} }""")]
    [InlineData(StoredFieldSettings)]
    public async Task FieldSettingsInTheFormMetadata_AreSavedAsTheyWereLoaded(string settings)
    {
        var form = Form();
        form["metadata"]![FieldSettingsKey] = settings;

        await AssertSavedAsLoadedAsync(form);
    }

    [Fact]
    public async Task EditingTheSettingsOfAField_KeepsTheStoredSettingsTheBuilderDoesNotKnow()
    {
        var form = Form();
        form["metadata"]![FieldSettingsKey] = StoredFieldSettings;

        var saved = await LoadAndSaveAsync(form, state =>
        {
            state.Fields.Single(field => field.FieldId == "height").Hidden = true;
            state.Fields.Single(field => field.FieldId == "species").FieldId = "tree_species";
        });

        var expected = JsonNode.Parse(StoredFieldSettings)!.AsObject();
        expected["tree_species"] = expected["species"]!.DeepClone();
        expected.Remove("species");
        expected["height"] = new JsonObject { ["hidden"] = true };
        Assert.Equal(Normalized(expected), Normalized(JsonNode.Parse((string)saved["metadata"]![FieldSettingsKey]!)));
    }

    [Fact]
    public async Task AFieldThatTakesAnotherId_DoesNotTakeTheSettingsStoredForThatId()
    {
        var form = Form();
        form["metadata"]![FieldSettingsKey] = StoredFieldSettings;

        var saved = await LoadAndSaveAsync(form, state => state.Fields.Single(field => field.FieldId == "height").FieldId = "removed_field");

        var settings = JsonNode.Parse((string)saved["metadata"]![FieldSettingsKey]!)!.AsObject();
        Assert.Equal(["species"], settings.Select(entry => entry.Key));
    }

    [Fact]
    public async Task EditingARuleOfAField_RemovesAnOutdatedSectionRuleMark()
    {
        var form = Form();
        form["metadata"]![FieldSettingsKey] =
            """{ "height": { "sectionRule": { "dependsOnFieldId": "plot_id", "operator": "equals", "value": "P-1" } } }""";

        var saved = await LoadAndSaveAsync(form, state =>
        {
            var height = state.Fields.Single(field => field.FieldId == "height");
            height.VisibilityDependsOn = "plot_id";
            height.VisibilityValue = "P-1";
        });

        Assert.Null(saved["metadata"]![FieldSettingsKey]);
    }

    [Fact]
    public async Task DeletingAField_RemovesItsStoredSettings()
    {
        var form = Form();
        form["metadata"]![FieldSettingsKey] = StoredFieldSettings;

        var saved = await LoadAndSaveAsync(form, state => state.Fields.RemoveAll(field => field.FieldId == "species"));

        var settings = JsonNode.Parse((string)saved["metadata"]![FieldSettingsKey]!)!.AsObject();
        Assert.Equal(["removed_field"], settings.Select(entry => entry.Key));
    }
}
