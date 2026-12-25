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
        page.Press("[data-datasec-tab='masks']");

        page.Use("[data-mask-role]", control => control.Change("*"));
        page.Use("[data-mask-service]", control => control.Change(layer.ServiceName));
        page.Await($"[data-mask-layer] option[value='{layer.LayerName}']");
        page.Use("[data-mask-layer]", control => control.Change(layer.LayerName));
        page.Await("select[data-mask-attribute] option[value='height']");
        page.Use("[data-mask-attribute]", control => control.Change("height"));
        page.Use("[data-mask-description]", control => control.Change("Hidden from the public map"));
        page.Use("[data-mask-form]", control => control.Submit());
        page.Press("[data-console-confirm-accept]");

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
    [Trait("Server", "Nightly")]
    public void TheRolesPage_OffersNoCustomRoleAndSaysWhereRolesComeFrom()
    {
        Skip.If(server.SkipReason is not null, server.SkipReason ?? string.Empty);
        using var console = new LiveConsole(server);

        var customRole = console.Render<OperateAccessRolesPage>().Await("[data-rbac-custom-role]:not([title^='Available once'])");

        Assert.True(customRole.IsDisabled(), "The page offers to create a custom role.");
        Assert.Equal(
            "Custom roles are not available. Per-service read and write roles come from identity-provider groups.",
            customRole.GetAttribute("title"));
    }

    [SkippableFact]
    public async Task CreatedExport_NamesTheLayerThatWasChosen()
    {
        var layer = await SeedLayerAsync();
        var exportId = $"export-{Guid.NewGuid():N}";
        using var console = new LiveConsole(server);
        var page = console.Render<OperateExportNewPage>();

        page.Await($"[data-export-service-select] option[value='{layer.ServiceName}']");
        page.Use("[data-export-service-select]", control => control.Change(layer.ServiceName));
        page.Await($"[data-export-layer-select] option[value='{SeededLayer.InspectionsIndexInService}']");
        page.Use("[data-export-layer-select]", control => control.Change($"{SeededLayer.InspectionsIndexInService}"));
        page.Use("[data-export-id]", control => control.Input(exportId));
        page.Press("[data-export-create]");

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
