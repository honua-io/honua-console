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

        Assert.Contains("photo", edited["sections"]![1]!["fieldIds"]!.AsArray().Select(id => (string?)id));
    }

    [Fact]
    public async Task AFieldThatOnlyItsSectionLists_CanBeMovedOut()
    {
        var form = Form();
        FieldOf(form, "photo").Remove("sectionId");

        var saved = await LoadAndSaveAsync(form, state => state.Fields.Single(field => field.FieldId == "photo").Group = "Plot");

        Assert.Equal("plot", (string?)FieldOf(saved, "photo")["sectionId"]);
        Assert.Contains("photo", saved["sections"]![0]!["fieldIds"]!.AsArray().Select(id => (string?)id));
        Assert.DoesNotContain("photo", saved["sections"]![1]!["fieldIds"]!.AsArray().Select(id => (string?)id));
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

    private static async Task AssertPlotStaysPrivateUntilChangedAsync(JsonObject form)
    {
        await AssertSavedAsLoadedAsync(form);
        var madePublic = await LoadAndSaveAsync(form, state => state.Fields.Single(field => field.FieldId == "plot_id").Private = false);

        Assert.False((bool?)FieldOf(madePublic, "plot_id")["private"]);
        Assert.Empty(madePublic["privacyPolicy"]!["privateFieldIds"]!.AsArray());
    }
}
