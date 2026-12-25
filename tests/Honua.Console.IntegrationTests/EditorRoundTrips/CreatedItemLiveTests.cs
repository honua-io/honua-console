using System.Text.Json.Nodes;
using AngleSharp.Dom;
using Bunit;
using Honua.Console.Shell.Pages;
using Microsoft.AspNetCore.Components;

namespace Honua.Console.IntegrationTests.EditorRoundTrips;

[Collection(EditorRoundTripCollection.Name)]
public sealed class CreatedItemLiveTests(EditorRoundTripFixture server)
{
    [SkippableFact]
    public async Task CreatedFieldMask_IsStoredAsItWasFilledIn()
    {
        var layer = await SeedLayerAsync();
        using var console = new LiveConsole(server);
        var page = console.Render<OperateDataSecurityPage>();
        page.Await("[data-datasec-tab='masks']").Click();

        page.Await("[data-mask-role]").Change("*");
        page.Find("[data-mask-service]").Change(layer.ServiceName);
        page.Await($"[data-mask-layer] option[value='{layer.LayerName}']");
        page.Find("[data-mask-layer]").Change(layer.LayerName);
        page.Await("select[data-mask-attribute] option[value='height']");
        page.Find("[data-mask-attribute]").Change("height");
        page.Find("[data-mask-description]").Change("Hidden from the public map");
        page.Find("[data-mask-form]").Submit();
        page.Await("[data-console-confirm-accept]").Click();

        await AssertStoredAsync(
            page,
            ("/api/v1/admin/field-mask-policies", policy => (string?)policy["service"] == layer.ServiceName),
            new JsonObject
            {
                ["role"] = "*",
                ["service"] = layer.ServiceName,
                ["layer"] = layer.LayerName,
                ["attribute"] = "height",
                ["description"] = "Hidden from the public map"
            });
    }

    [SkippableFact]
    public async Task CreatedRole_IsStoredAsItWasFilledIn()
    {
        Skip.If(server.SkipReason is not null, server.SkipReason ?? string.Empty);
        var name = $"Surveyor {Guid.NewGuid():N}";
        using var console = new LiveConsole(server);
        var page = console.Render<OperateAccessRolesPage>();
        var customRole = page.Await("[data-rbac-custom-role]:not([title^='Available once'])");
        Skip.If(customRole.IsDisabled(), "This server version takes roles from the identity provider and stores no custom roles.");
        customRole.Click();

        page.Await("[data-rbac-new-role-name]");
        page.Find("[data-rbac-new-role-name]").Input(name);
        page.Find("[data-rbac-new-role-name]").Closest("label")!.NextElementSibling!.QuerySelector("input")!.Input("Checks field data");
        foreach (var label in new[] { "Comment", "Publish" })
        {
            page.FindAll(".rbac-create-grant").Single(grant => grant.TextContent.Trim() == label).QuerySelector("input")!.Change(true);
        }

        page.Find("[data-rbac-create-form]").Submit();
        page.WaitForState(() => !console.Writes.IsEmpty, LivePage.Patience);

        // The server counts every other permission as one to view public content.
        await AssertStoredAsync(
            page,
            (console.Writes.Single().Target.PathAndQuery, role => (string?)role["name"] == name),
            JsonNode.Parse($$"""
                {"name":"{{name}}","description":"Checks field data","isCustom":true,"grants":[
                  {"permission":"view-public","grant":"granted","qualifier":null},
                  {"permission":"comment","grant":"granted","qualifier":null},
                  {"permission":"draft","grant":"not-granted","qualifier":null},
                  {"permission":"publish","grant":"granted","qualifier":null},
                  {"permission":"manage-roles","grant":"not-granted","qualifier":null}]}
                """)!.AsObject());
    }

    [SkippableFact]
    public async Task CreatedExport_NamesTheLayerThatWasChosen()
    {
        var layer = await SeedLayerAsync();
        var exportId = $"export-{Guid.NewGuid():N}";
        using var console = new LiveConsole(server);
        var page = console.Render<OperateExportNewPage>();

        page.Await($"[data-export-service-select] option[value='{layer.ServiceName}']");
        page.Find("[data-export-service-select]").Change(layer.ServiceName);
        page.Await($"[data-export-layer-select] option[value='{SeededLayer.InspectionsIndexInService}']");
        page.Find("[data-export-layer-select]").Change($"{SeededLayer.InspectionsIndexInService}");
        page.Find("[data-export-id]").Input(exportId);
        page.Find("[data-export-create]").Click();

        const string exports = "/api/v1/admin/exports";
        await AssertStoredAsync(page, (exports, export => (string?)export["id"] == exportId), new JsonObject { ["id"] = exportId });
        await AssertStoredAsync(
            page,
            (exports, source => (string?)source["serviceId"] == layer.ServiceName),
            new JsonObject { ["kind"] = "layer", ["serviceId"] = layer.ServiceName, ["layerId"] = SeededLayer.InspectionsIndexInService });
    }

    private async Task<SeededLayer> SeedLayerAsync()
    {
        Skip.If(server.SkipReason is not null, server.SkipReason ?? string.Empty);
        return await SeededLayer.CreateAsync(server);
    }

    private async Task AssertStoredAsync(
        IRenderedComponent<IComponent> page, (string ListPath, Func<JsonObject, bool> IsTheItem) stored, JsonObject expected)
    {
        var deadline = DateTimeOffset.UtcNow + LivePage.Patience;
        JsonObject? item;
        while ((item = ObjectsIn(await server.GetAsync(stored.ListPath)).FirstOrDefault(stored.IsTheItem)) is null)
        {
            Assert.True(DateTimeOffset.UtcNow < deadline, $"The new item is not in {stored.ListPath}. The page shows: {page.ShownText()}");
            await Task.Delay(200);
        }

        var filledIn = new JsonObject(expected.Select(member => KeyValuePair.Create(member.Key, item[member.Key]?.DeepClone())));
        Assert.Empty(JsonDifference.Between(expected, filledIn));
    }

    private static IEnumerable<JsonObject> ObjectsIn(JsonNode? node) => node switch
    {
        JsonObject item => item.SelectMany(member => ObjectsIn(member.Value)).Prepend(item),
        JsonArray items => items.SelectMany(ObjectsIn),
        _ => []
    };
}
