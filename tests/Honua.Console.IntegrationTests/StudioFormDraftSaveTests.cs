using System.Text.Json.Nodes;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using static Honua.Console.IntegrationTests.StudioFormRoundTrip;

namespace Honua.Console.IntegrationTests;

// The server stores drafts it would not publish; the builder must not lose anything from those either.
public sealed class StudioFormDraftSaveTests
{
    [Fact]
    public async Task AFieldThatOnlyItsSectionLists_StaysInTheRepeatGroup()
    {
        var form = Form();
        FieldOf(form, "photo").Remove("sectionId");
        form["sections"]![1]!["fieldIds"] = new JsonArray("photo", "height", "species");

        await AssertSavedAsLoadedAsync(form);
        var edited = await LoadAndSaveAsync(form, state =>
        {
            Assert.Equal("Trees", state.Fields.Single(field => field.FieldId == "photo").Group);
            state.Fields.Add(new StudioFormFieldEditor { FieldId = "girth", Label = "Girth", Group = "Trees" });
        });

        Assert.Equal(["species", "height", "photo", "girth"], ListedIn(edited, "trees"));
    }

    [Theory]
    [InlineData("", new string[0])]
    [InlineData("Photos", new[] { "photos" })]
    public async Task AFieldThatIsMoved_LeavesEverySectionThatListedIt(string newSection, string[] listedIn)
    {
        var form = Form();
        form["sections"]![0]!["fieldIds"]!.AsArray().Add("photo");

        await AssertSavedAsLoadedAsync(form);
        var saved = await LoadAndSaveAsync(form, state => state.Fields.Single(field => field.FieldId == "photo").Group = newSection);

        var sectionIds = saved["sections"]!.AsArray().Select(section => (string)section!["sectionId"]!);
        Assert.Equal(listedIn, sectionIds.Where(sectionId => ListedIn(saved, sectionId).Contains("photo")));
    }

    [Fact]
    public async Task AFieldAddedToASectionThatListsNone_LeavesTheOthersInTheSection()
    {
        var form = Form();
        form["sections"]![1]!["fieldIds"] = new JsonArray();

        await AssertSavedAsLoadedAsync(form);
        var saved = await LoadAndSaveAsync(form, state => state.Fields.Add(new StudioFormFieldEditor { FieldId = "girth", Group = "Trees" }));

        Assert.Equal(["species", "height", "photo", "girth"], ListedIn(saved, "trees"));
    }

    [Fact]
    public async Task AFieldThatGetsItsIdLater_IsListedInItsSection()
    {
        var form = Form();
        FieldOf(form, "height")["fieldId"] = null;
        form["sections"]![1]!["fieldIds"] = new JsonArray("species", "photo");

        var saved = await LoadAndSaveAsync(form, state => state.Fields.Single(field => field.FieldId.Length == 0).FieldId = "height");

        Assert.Equal(["species", "height", "photo"], ListedIn(saved, "trees"));
    }

    [Fact]
    public async Task ADeletedDuplicate_LeavesTheIdInTheOtherSectionOnly()
    {
        var form = Form();
        FieldOf(form, "visited_on")["fieldId"] = "height";
        form["sections"]![0]!["fieldIds"] = new JsonArray("plot_id", "height");

        var saved = await LoadAndSaveAsync(form, state => state.Fields.Remove(state.Fields.First(field => field.FieldId == "height")));

        Assert.Equal(["plot_id"], ListedIn(saved, "plot"));
        Assert.Equal(["species", "height", "photo"], ListedIn(saved, "trees"));
    }

    [Fact]
    public async Task ReorderedFields_ReorderTheirSection()
    {
        var form = Form();
        form["sections"]![1]!["fieldIds"] = new JsonArray("photo", "height", "species");

        var saved = await LoadAndSaveAsync(form, state => state.Fields.Reverse(2, 2));

        Assert.Equal(["height", "species", "photo"], ListedIn(saved, "trees"));
    }

    [Fact]
    public async Task ARenamedField_KeepsItsPlaceInItsSection()
    {
        var saved = await LoadAndSaveAsync(Form(), state => state.Fields.Single(field => field.FieldId == "height").FieldId = "tree_height");

        Assert.Equal(["species", "tree_height", "photo"], ListedIn(saved, "trees"));
    }

    [Fact]
    public async Task AFieldThatOnlyItsSectionLists_CanBeMovedOut()
    {
        var form = Form();
        FieldOf(form, "photo").Remove("sectionId");

        var saved = await LoadAndSaveAsync(form, state => state.Fields.Single(field => field.FieldId == "photo").Group = "Plot");

        Assert.Equal("plot", (string?)FieldOf(saved, "photo")["sectionId"]);
        Assert.Contains("photo", ListedIn(saved, "plot"));
        Assert.DoesNotContain("photo", ListedIn(saved, "trees"));
    }

    [Fact]
    public async Task ASectionWithoutAnId_KeepsItsRepeatSettings()
    {
        var form = Form();
        var trees = form["sections"]![1]!.AsObject();
        trees.Remove("sectionId");
        foreach (var fieldId in new[] { "species", "height", "photo" })
        {
            FieldOf(form, fieldId).Remove("sectionId");
        }

        var saved = await LoadAndSaveAsync(form);

        trees["sectionId"] = "trees";
        Assert.Equal(Normalized(form), Normalized(saved));
    }

    [Fact]
    public async Task AFieldMarkedPrivateOnlyOnItself_StaysPrivateUntilChanged()
    {
        var form = Form();
        form["privacyPolicy"]!["privateFieldIds"] = new JsonArray();

        await AssertPlotStaysPrivateUntilChangedAsync(form);
    }

    [Fact]
    public async Task AFieldMarkedPrivateOnlyInTheList_StaysPrivateUntilChanged()
    {
        var form = Form();
        FieldOf(form, "plot_id")["private"] = false;
        form["privacyPolicy"]!["privateFieldIds"] = new JsonArray("Plot_ID");

        await AssertPlotStaysPrivateUntilChangedAsync(form);
    }

    [Fact]
    public async Task AnAttachmentRuleWithOtherIdCasing_IsSavedAsItWasLoaded()
    {
        var form = Form();
        form["attachmentPolicy"]!["fields"]![0]!["fieldId"] = "Photo";

        await AssertSavedAsLoadedAsync(form);
    }

    [Fact]
    public async Task AnImportedMediaField_KeepsItsAttachmentRuleUntilItsTypeChanges()
    {
        var form = Form();
        FieldOf(form, "photo")["type"] = "media";

        await AssertSavedAsLoadedAsync(form);
        var saved = await LoadAndSaveAsync(form, state => state.Fields.Single(field => field.FieldId == "photo").Type = "text");

        Assert.Empty(saved["attachmentPolicy"]!["fields"]!.AsArray());
    }

    [Theory]
    [InlineData("height")]
    [InlineData(null)]
    public async Task FieldsThatShareAnIdOrHaveNone_KeepTheirOwnSettings(string? fieldId)
    {
        var form = Form();
        foreach (var field in new[] { FieldOf(form, "visited_on"), FieldOf(form, "height") })
        {
            field["fieldId"] = fieldId;
        }

        form["sections"]![0]!["fieldIds"] = fieldId is null ? new JsonArray("plot_id") : new JsonArray("plot_id", fieldId);
        form["sections"]![1]!["fieldIds"] = fieldId is null ? new JsonArray("species", "photo") : new JsonArray("species", fieldId, "photo");

        await AssertSavedAsLoadedAsync(form);
    }

    [Fact]
    public async Task ADeletedDuplicate_LeavesTheAttachmentRuleToTheOtherField()
    {
        var form = Form();
        form["fields"]!.AsArray().Add(FieldOf(form, "photo").DeepClone());
        var rule = form["attachmentPolicy"]!["fields"]![0]!;

        await AssertSavedAsLoadedAsync(form);
        var saved = await LoadAndSaveAsync(form, state => state.Fields.Remove(state.Fields.First(field => field.FieldId == "photo")));

        Assert.Equal(Normalized(rule), Normalized(Assert.Single(saved["attachmentPolicy"]!["fields"]!.AsArray())));
    }

    [Fact]
    public async Task AMediaFieldMadeOptional_NoLongerNeedsAnAttachment()
    {
        var form = Form();
        FieldOf(form, "photo")["type"] = "media";

        var saved = await LoadAndSaveAsync(form, state => state.Fields.Single(field => field.FieldId == "photo").Required = false);

        Assert.False((bool?)Assert.Single(saved["attachmentPolicy"]!["fields"]!.AsArray())!["required"]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public async Task ABlankDefault_IsSavedAsItWasLoaded(string defaultValue)
    {
        var form = Form();
        FieldOf(form, "plot_id")["defaultValue"] = defaultValue;

        await AssertSavedAsLoadedAsync(form);
    }

    [Fact]
    public async Task AnEditedChoiceOfAnUnfamiliarDomain_KeepsTheDomainType()
    {
        var form = Form();
        FieldOf(form, "species")["domain"]!["type"] = "lookup";

        var saved = await LoadAndSaveAsync(form, state => state.Fields.Single(field => field.FieldId == "species").Choices += "\nelm=Elm");

        Assert.Equal("lookup", (string?)FieldOf(saved, "species")["domain"]!["type"]);
    }

    [Fact]
    public async Task AClearedThreshold_IsNotSaved()
    {
        var form = Form();
        FieldOf(form, "height")["validation"] = JsonNode.Parse("""[ { "ruleId": "tallest", "type": "max", "parameters": { "value": 90 } } ]""");

        var saved = await LoadAndSaveAsync(form, state => state.Fields.Single(field => field.FieldId == "height").ValidationValue = string.Empty);

        Assert.Null(FieldOf(saved, "height")["validation"]![0]!["parameters"]?["value"]);
    }

    [Fact]
    public async Task ARelabelledChoice_ChangesOnlyItsLabel()
    {
        var form = Form();
        AddUnknownProperties(form, typeof(HonuaFormPackageDocument));

        var saved = await LoadAndSaveAsync(form, state =>
        {
            var species = state.Fields.Single(field => field.FieldId == "species");
            species.Choices = species.Choices.Replace("oak=Oak", "oak=Oak tree", StringComparison.Ordinal);
        });

        FieldOf(form, "species")["domain"]!["choices"]![0]!["label"] = "Oak tree";
        Assert.Equal(Normalized(form), Normalized(saved));
    }

    private static IEnumerable<string?> ListedIn(JsonObject form, string sectionId) =>
        form["sections"]!.AsArray().Single(section => (string?)section!["sectionId"] == sectionId)!["fieldIds"]!.AsArray().Select(id => (string?)id);

    private static async Task AssertPlotStaysPrivateUntilChangedAsync(JsonObject form)
    {
        await AssertSavedAsLoadedAsync(form);
        var madePublic = await LoadAndSaveAsync(form, state => state.Fields.Single(field => field.FieldId == "plot_id").Private = false);

        Assert.False((bool?)FieldOf(madePublic, "plot_id")["private"]);
        Assert.Empty(madePublic["privacyPolicy"]!["privateFieldIds"]!.AsArray());
    }
}
