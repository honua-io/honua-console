using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.IntegrationTests;

public sealed class StudioFormUnchangedSaveTests
{
    private const string UnknownProperty = "addedByALaterServer";

    private const string CompleteForm = """
        {
          "schemaVersion": "honua.form-package.v1",
          "formId": "tree-survey",
          "title": "Tree survey",
          "description": "One plot with its trees",
          "expressionLanguage": "xlsform",
          "target": { "serviceId": "forestry", "layerId": 3 },
          "sections": [
            { "sectionId": "plot", "label": "Plot", "description": "The plot itself", "fieldIds": ["plot_id", "visited_on"], "repeatable": false },
            { "sectionId": "trees", "label": "Trees", "description": "One entry per tree", "fieldIds": ["species", "height", "photo"], "repeatable": true, "minInstances": 1, "maxInstances": 25 }
          ],
          "fields": [
            {
              "fieldId": "plot_id", "label": "Plot", "hint": "Number on the post", "type": "text", "targetField": "plot_id", "sectionId": "plot",
              "required": true, "readOnly": false, "private": true, "defaultValue": "P-1",
              "validation": [
                { "ruleId": "plot-format", "type": "regex", "message": "Use P-1", "parameters": { "pattern": "^P-\\d+$" } },
                { "ruleId": "plot-length", "type": "maxLength", "message": "Too long", "parameters": { "value": 12 } }
              ]
            },
            {
              "fieldId": "visited_on", "label": "Visited on", "type": "date", "targetField": "visited_on", "sectionId": "plot",
              "required": false, "readOnly": true, "private": false, "validation": [], "calculatedExpression": "today()"
            },
            {
              "fieldId": "species", "label": "Species", "type": "choice", "targetField": "species", "sectionId": "trees",
              "required": true, "readOnly": false, "private": false, "validation": [],
              "domain": { "type": "codedValue", "choices": [ { "code": "oak", "label": "Oak" }, { "code": 7, "label": "Other" } ] },
              "visibility": { "dependsOnFieldId": "plot_id", "operator": "notEquals", "value": "P-0" }
            },
            {
              "fieldId": "height", "label": "Height", "type": "number", "targetField": "height_m", "sectionId": "trees",
              "required": false, "readOnly": false, "private": false, "validation": [],
              "domain": { "type": "range", "choices": [], "min": 0, "max": 120.5 },
              "relevanceExpression": "${species} != ''", "constraintExpression": ". > 0", "constraintMessage": "Enter the height in metres"
            },
            {
              "fieldId": "photo", "label": "Photo", "type": "attachment", "sectionId": "trees",
              "required": true, "readOnly": false, "private": false, "validation": []
            }
          ],
          "submitPolicy": { "allowedOperations": ["create", "update"], "requiresGeometry": false, "allowAttachments": true, "maxOfflineAgeSeconds": 86400 },
          "attachmentPolicy": {
            "enabled": true, "maxAttachmentsPerSubmission": 30, "maxAttachmentBytes": 5000000, "maxTotalBytes": 90000000,
            "allowedContentTypes": ["image/jpeg"],
            "fields": [ { "fieldId": "photo", "maxCount": 2, "allowedContentTypes": ["image/jpeg"], "required": true } ],
            "requireExifStripping": true, "requireFaceBlur": true, "requireRedaction": true
          },
          "privacyPolicy": { "privateFieldIds": ["plot_id"], "requiredTransformations": ["auditOnly"], "captureActor": false, "captureDeviceId": false, "retentionDays": 90 },
          "offlinePolicy": {
            "enabled": true, "preferredTransports": ["fieldcollection"], "replicaTransportEnabled": false,
            "fieldCollectionTransportEnabled": true, "conflictReviewMode": "lastWriteWins"
          },
          "provenance": { "source": "xlsform", "sourceVersion": "2026-12" },
          "metadata": { "owner": "forestry" }
        }
        """;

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

    [Theory]
    [InlineData(true, "[]")]
    [InlineData(false, """[ "Plot_ID" ]""")]
    public async Task APrivateField_StaysPrivateTheWayItWasStored(bool isPrivate, string privateFieldIds)
    {
        var form = Form();
        FieldOf(form, "plot_id")["private"] = isPrivate;
        form["privacyPolicy"]!["privateFieldIds"] = JsonNode.Parse(privateFieldIds);

        await AssertSavedAsLoadedAsync(form);
        var madePublic = await LoadAndSaveAsync(form, state => state.Fields.Single(field => field.FieldId == "plot_id").Private = false);

        Assert.False((bool?)FieldOf(madePublic, "plot_id")["private"]);
        Assert.Empty(madePublic["privacyPolicy"]!["privateFieldIds"]!.AsArray());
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

    private static JsonObject Form() => JsonNode.Parse(CompleteForm)!.AsObject();

    private static JsonObject FieldOf(JsonObject form, string fieldId) =>
        form["fields"]!.AsArray().Single(field => (string?)field!["fieldId"] == fieldId)!.AsObject();

    private static async Task AssertSavedAsLoadedAsync(JsonObject form)
    {
        var saved = await LoadAndSaveAsync(form);

        Assert.Equal(Normalized(form), Normalized(saved));
    }

    private static async Task<JsonObject> LoadAndSaveAsync(JsonObject form, Action<StudioFormEditorState>? edit = null)
    {
        var server = new FormServer(form);
        var address = new Uri("https://honua.test");
        using var httpClient = new HttpClient(server) { BaseAddress = address };
        using var client = new HonuaFormPackageHttpClient(httpClient, new HonuaFormPackageClientOptions(address));
        var source = new HonuaServerStudioFormPackageDataSource(client);

        var state = (await source.LoadAsync("tree-survey")).State!;
        edit?.Invoke(state);
        var result = await source.SaveDraftAsync(state);

        Assert.True(result.Succeeded, result.Message);
        return server.SavedForm!;
    }

    private static void AddUnknownProperties(JsonObject form, Type contract) =>
        Visit(form, contract, (node, _) => node[UnknownProperty] = new JsonObject { ["kept"] = true });

    private static void Visit(JsonObject node, Type contract, Action<JsonObject, Type> visit)
    {
        foreach (var (name, type) in PropertiesOf(contract))
        {
            var itemType = type.GetElementType() ?? type;
            if (itemType.Assembly != typeof(HonuaFormPackageDocument).Assembly)
            {
                continue;
            }

            var children = node[name] is JsonArray items ? items.OfType<JsonObject>() : new[] { node[name] }.OfType<JsonObject>();
            foreach (var child in children)
            {
                Visit(child, itemType, visit);
            }
        }

        visit(node, contract);
    }

    private static IEnumerable<(string Name, Type Type)> PropertiesOf(Type contract) =>
        contract.GetProperties()
            .Select(property => (property.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name, property.PropertyType))
            .Where(property => property.Name is not null)
            .Select(property => (property.Name!, property.PropertyType));

    private static string Normalized(JsonNode? node) =>
        Sorted(node)?.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) ?? "null";

    private static JsonNode? Sorted(JsonNode? node) => node switch
    {
        JsonObject properties => new JsonObject(properties
            .Where(property => property.Value is not null)
            .OrderBy(property => property.Key, StringComparer.Ordinal)
            .Select(property => KeyValuePair.Create(property.Key, Sorted(property.Value)))),
        JsonArray items => new JsonArray(items.Select(Sorted).ToArray()),
        _ => node?.DeepClone()
    };

    private sealed class FormServer(JsonObject form) : HttpMessageHandler
    {
        public JsonObject? SavedForm { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Content is not null)
            {
                SavedForm = JsonNode.Parse(await request.Content.ReadAsStringAsync(cancellationToken))!.AsObject();
            }

            var version = new JsonObject
            {
                ["formId"] = "tree-survey",
                ["version"] = 4,
                ["status"] = "draft",
                ["etag"] = "\"4\"",
                ["package"] = (SavedForm ?? form).DeepClone()
            };
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(version.ToJsonString(), Encoding.UTF8, "application/json")
            };
        }
    }
}
