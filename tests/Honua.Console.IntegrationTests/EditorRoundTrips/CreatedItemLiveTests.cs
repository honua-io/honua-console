using System.Text.Json.Nodes;
using AngleSharp.Dom;
using Bunit;
using Honua.Console.Shell.Pages;

namespace Honua.Console.IntegrationTests.EditorRoundTrips;

[Collection(EditorRoundTripCollection.Name)]
public sealed class CreatedItemLiveTests(EditorRoundTripFixture server)
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(15);

    [SkippableFact]
    public async Task CreatedFieldMask_IsStoredAsItWasFilledIn()
    {
        var layer = await SeedLayerAsync();
        using var console = new LiveConsole(server);
        var page = console.Render<OperateDataSecurityPage>();
        page.WaitForElement("[data-datasec-tab='masks']", Patience).Click();

        page.WaitForElement("[data-mask-role]", Patience).Change("*");
        page.Find("[data-mask-service]").Change(layer.ServiceName);
        page.WaitForElement($"[data-mask-layer] option[value='{layer.LayerName}']", Patience);
        page.Find("[data-mask-layer]").Change(layer.LayerName);
        page.WaitForElement("select[data-mask-attribute] option[value='height']", Patience);
        page.Find("[data-mask-attribute]").Change("height");
        page.Find("[data-mask-description]").Change("Hidden from the public map");
        page.Find("[data-mask-form]").Submit();
        page.WaitForElement("[data-console-confirm-accept]", Patience).Click();

        await AssertStoredAsync(
            "/api/v1/admin/field-mask-policies",
            policy => (string?)policy["service"] == layer.ServiceName,
            new JsonObject
            {
                ["role"] = "*", ["service"] = layer.ServiceName, ["layer"] = layer.LayerName,
                ["attribute"] = "height", ["description"] = "Hidden from the public map"
            });
    }

    [SkippableFact]
    public async Task CreatedRole_IsStoredAsItWasFilledIn()
    {
        Skip.If(server.SkipReason is not null, server.SkipReason ?? string.Empty);
        var name = $"Surveyor {Guid.NewGuid():N}";
        using var console = new LiveConsole(server);
        var page = console.Render<OperateAccessRolesPage>();
        page.WaitForElement("[data-rbac-custom-role]:not([disabled])", Patience).Click();

        page.Find("[data-rbac-new-role-name]").Input(name);
        page.Find("[data-rbac-new-role-name]").Closest("label")!.NextElementSibling!.QuerySelector("input")!.Input("Checks field data");
        foreach (var label in new[] { "Comment", "Publish" })
        {
            page.FindAll(".rbac-create-grant").Single(grant => grant.TextContent.Trim() == label).QuerySelector("input")!.Change(true);
        }

        page.Find("[data-rbac-create-form]").Submit();

        await AssertStoredAsync(
            "/api/v1/console/access/live/roles",
            role => (string?)role["name"] == name,
            JsonNode.Parse($$"""
                {"name":"{{name}}","description":"Checks field data","isBuiltIn":false,
                 "grants":[{"permission":"comment","grant":"granted"},{"permission":"publish","grant":"granted"}]}
                """)!.AsObject());
    }

    [SkippableFact]
    public async Task CreatedExport_NamesTheLayerThatWasChosen()
    {
        var layer = await SeedLayerAsync();
        var exportId = $"export-{Guid.NewGuid():N}";
        using var console = new LiveConsole(server);
        var page = console.Render<OperateExportNewPage>();

        page.WaitForElement($"[data-export-service-select] option[value='{layer.ServiceName}']", Patience);
        page.Find("[data-export-service-select]").Change(layer.ServiceName);
        page.WaitForElement("[data-export-layer-select]:not([disabled])", Patience);
        page.Find("[data-export-id]").Input(exportId);
        page.Find("[data-export-create]").Click();

        await AssertStoredAsync(
            "/api/v1/admin/exports",
            export => (string?)export["id"] == exportId,
            new JsonObject
            {
                ["source"] = new JsonObject
                {
                    ["kind"] = "layer", ["serviceId"] = layer.ServiceName, ["layerId"] = SeededLayer.IndexInService
                }
            });
    }

    private async Task<SeededLayer> SeedLayerAsync()
    {
        Skip.If(server.SkipReason is not null, server.SkipReason ?? string.Empty);
        return await SeededLayer.CreateAsync(server);
    }

    private async Task AssertStoredAsync(string listPath, Func<JsonNode, bool> isTheItem, JsonObject expected)
    {
        var deadline = DateTimeOffset.UtcNow + Patience;
        JsonNode list;
        while ((list = await server.GetAsync(listPath)) is not null)
        {
            var stored = ObjectsIn(list).FirstOrDefault(isTheItem);
            if (stored is not null)
            {
                var filledIn = new JsonObject(expected.Select(member => KeyValuePair.Create(member.Key, stored[member.Key]?.DeepClone())));
                Assert.Empty(JsonDifference.Between(expected, filledIn));
                return;
            }

            Assert.True(DateTimeOffset.UtcNow < deadline, $"The new item is not in {listPath}: {list.ToJsonString()}");
            await Task.Delay(200);
        }
    }

    private static IEnumerable<JsonObject> ObjectsIn(JsonNode? node) => node switch
    {
        JsonObject item => item.SelectMany(member => ObjectsIn(member.Value)).Prepend(item),
        JsonArray items => items.SelectMany(ObjectsIn),
        _ => []
    };
}
