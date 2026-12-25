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

// Loads a form through the builder and returns what a save sends to the server.
internal static class StudioFormRoundTrip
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

    internal static JsonObject Form() => JsonNode.Parse(CompleteForm)!.AsObject();

    internal static JsonObject FieldOf(JsonObject form, string fieldId) =>
        form["fields"]!.AsArray().Single(field => (string?)field!["fieldId"] == fieldId)!.AsObject();

    internal static async Task AssertSavedAsLoadedAsync(JsonObject form)
    {
        var saved = await LoadAndSaveAsync(form);

        Assert.Equal(Normalized(form), Normalized(saved));
    }

    internal static async Task<JsonObject> LoadAndSaveAsync(JsonObject form, Action<StudioFormEditorState>? edit = null)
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

    internal static void AddUnknownProperties(JsonObject form, Type contract) =>
        Visit(form, contract, (node, _) => node[UnknownProperty] = new JsonObject { ["kept"] = true });

    internal static void Visit(JsonObject node, Type contract, Action<JsonObject, Type> visit)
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

    internal static IEnumerable<(string Name, Type Type)> PropertiesOf(Type contract) =>
        contract.GetProperties()
            .Select(property => (property.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name, property.PropertyType))
            .Where(property => property.Name is not null)
            .Select(property => (property.Name!, property.PropertyType));

    internal static string Normalized(JsonNode? node) =>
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
            if (!ServerFormRoutes.Maps(request))
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }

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
