using System.Text.Json.Nodes;
using Bunit;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Components.Operate;
using Honua.Console.Shell.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests.EditorRoundTrips;

internal abstract class LayerEditor : StoredDocumentEditor
{
    protected SeededLayer Layer { get; private set; } = null!;

    public override IReadOnlyList<AllowedDifference> AllowedDifferences =>
        [new("$.everythingElse.revision", "The server counts every saved change of its metadata.")];

    public override Task<JsonNode> ReadAsync() => Layer.ReadAsync();

    protected override async Task SeedAsync() => Layer = await SeededLayer.CreateAsync(Server);

    protected IRenderedComponent<OperateLayerDetailPage> RenderWorkbench(LiveConsole console, string tab)
    {
        console.Services.GetRequiredService<NavigationManager>().NavigateTo($"/operate/layers/{Layer.ConsoleId}?tab={tab}");
        return console.Render<OperateLayerDetailPage>(page => page.Add(component => component.ResourceId, Layer.ConsoleId));
    }
}

internal sealed class LayerFilterEditor : LayerEditor
{
    public override string Name => "Layer filter";

    public override IReadOnlyList<PageWrite> Covers =>
        Writes<LayerFieldsAndFilterPanel>("IConsoleLayerFilterOperation.SaveFilterAsync");

    public override IReadOnlyList<string> PathsTheChangeTouches => ["$.layer.permanentFilter.expression"];

    protected override string SaveButton => "[data-filter-save]";

    public override void ChangeOneControl(IRenderedComponent<IComponent> page) =>
        page.Find("[data-filter-expression]").Input("floors > 1");

    protected override IRenderedComponent<IComponent> Render(LiveConsole console) =>
        console.Render<OperateLayerFilterPage>(page => page.Add(component => component.ResourceId, Layer.ConsoleId));
}

internal sealed class LayerFieldsEditor : LayerEditor
{
    public override string Name => "Layer fields: alias, visibility and value list";

    public override IReadOnlyList<PageWrite> Covers =>
        Writes<LayerFieldsAndFilterPanel>("IConsoleLayerFieldsOperation.SetFieldsConfigurationAsync");

    public override IReadOnlyList<string> PathsTheChangeTouches => ["$.layer.schemaFields[1].alias"];

    protected override string SaveButton => "[data-fields-save-all]";

    public override void ChangeOneControl(IRenderedComponent<IComponent> page) =>
        page.Find("[data-field-name='name'] [data-field-alias]").Input("Official name");

    protected override IRenderedComponent<IComponent> Render(LiveConsole console) => RenderWorkbench(console, "fields");
}

internal sealed class LayerRelationshipsEditor : LayerEditor
{
    public override string Name => "Layer relationships";

    public override IReadOnlyList<PageWrite> Covers =>
        Writes<LayerRelationshipsPanel>("IConsoleLayerRelationshipsOperation.SetRelationshipsAsync");

    public override IReadOnlyList<string> PathsTheChangeTouches => ["$.layer.relationships[0].name"];

    protected override string SaveButton => "[data-rel-save]";

    public override void ChangeOneControl(IRenderedComponent<IComponent> page) =>
        page.Find("[data-rel-name]").Change("Yearly inspections");

    protected override IRenderedComponent<IComponent> Render(LiveConsole console) => RenderWorkbench(console, "relationships");
}

internal sealed class LayerSettingsEditor : LayerEditor
{
    public override string Name => "Layer settings";

    public override IReadOnlyList<PageWrite> Covers =>
        Writes<LayerSettingsPanel>("IConsoleLayerMetadataOperation.SetEditingAsync");

    public override IReadOnlyList<string> PathsTheChangeTouches => ["$.layer.display.minScale"];

    protected override string SaveButton => "[data-settings-save]";

    public override void ChangeOneControl(IRenderedComponent<IComponent> page) =>
        page.Find("[data-settings-min-scale]").Change("90000");

    protected override IRenderedComponent<IComponent> Render(LiveConsole console) => RenderWorkbench(console, "settings");
}

internal sealed class LayerStyleEditor : LayerEditor
{
    public override string Name => "Layer style and popup";

    public override IReadOnlyList<PageWrite> Covers =>
        Writes<LayerStyleBuilderPanel>("IOperateLayerStyleOverrideDataSource.SaveOverrideAsync");

    public override IReadOnlyList<string> PathsTheChangeTouches =>
        ["$.layer.extensions.geoservices:drawingInfo.labelingInfo[0].symbol.font.size"];

    protected override string SaveButton => "[data-layer-style-save]";

    protected override string NothingToSaveMessage => "[data-layer-style-unchanged]";

    public override void VisitEveryMode(IRenderedComponent<IComponent> page)
    {
        page.Find("[data-style-renderer-type='simple']").Click();
        page.Find("[data-style-restore-renderer]").Click();
        page.Find("[data-style-labels-enabled]").Change(false);
        page.Find("[data-style-labels-enabled]").Change(true);
    }

    public override void ChangeOneControl(IRenderedComponent<IComponent> page) =>
        page.Find("[data-style-label-size]").Change("14");

    protected override IRenderedComponent<IComponent> Render(LiveConsole console) => RenderWorkbench(console, "style");
}

internal sealed class LayerDiscoveryEditor : LayerEditor
{
    public override string Name => "Discovery metadata and custom fields";

    public override IReadOnlyList<PageWrite> Covers =>
        Writes<DiscoveryMetadataEditor>("IHonuaDiscoveryMetadataClient.UpdateDiscoveryAsync");

    public override IReadOnlyList<string> PathsTheChangeTouches => ["$.layer.metadata.customFields.review_year"];

    protected override string SaveButton => "[data-discovery-save]";

    protected override string RefusalMessage => "[data-discovery-validation-error]";

    public override void ChangeOneControl(IRenderedComponent<IComponent> page) =>
        page.Find("[data-discovery-custom='review_year']").Change("2027");

    protected override IRenderedComponent<IComponent> Render(LiveConsole console) => RenderWorkbench(console, "overview");
}

internal sealed class ServiceAccessEditor : LayerEditor
{
    public override string Name => "Service access policy";

    public override IReadOnlyList<PageWrite> Covers =>
        Writes<OperateServiceDetailPage>("IServiceConfigurationOperation.UpdateAccessPolicyAsync");

    public override IReadOnlyList<string> PathsTheChangeTouches => ["$.service.accessPolicy.allowAnonymous"];

    protected override string SaveButton => "[data-save-access]";

    public override void ChangeOneControl(IRenderedComponent<IComponent> page) =>
        page.Find("[data-allow-anonymous]").Change(false);

    protected override void PressSave(IRenderedComponent<IComponent> page)
    {
        base.PressSave(page);
        AcceptConfirmation(page);
    }

    protected override IRenderedComponent<IComponent> Render(LiveConsole console) =>
        console.Render<OperateServiceDetailPage>(page => page.Add(component => component.ServiceName, Layer.ServiceName));
}

internal sealed class ServiceProtocolsEditor : LayerEditor
{
    public override string Name => "Service protocols";

    public override IReadOnlyList<PageWrite> Covers =>
        Writes<OperateServiceDetailPage>("IServiceConfigurationOperation.UpdateProtocolsAsync");

    public override IReadOnlyList<string> PathsTheChangeTouches => ["$.service.protocols"];

    protected override string SaveButton => "[data-save-protocols]";

    public override void ChangeOneControl(IRenderedComponent<IComponent> page) =>
        page.Find("[data-protocol='Wfs20']").Change(false);

    protected override IRenderedComponent<IComponent> Render(LiveConsole console) =>
        console.Render<OperateServiceDetailPage>(page => page.Add(component => component.ServiceName, Layer.ServiceName));
}

internal sealed class SharedStyleRendererEditor : LayerEditor
{
    public override string Name => "Shared style in renderer mode";

    public override IReadOnlyList<PageWrite> Covers =>
        Writes<StudioStyleEditorPage>("IStudioMapStyleCatalogDataSource.SaveStylesheetBoundAsync");

    public override IReadOnlyList<string> PathsTheChangeTouches => ["$.layer.extensions.geoservices:drawingInfo.transparency"];

    protected override string SaveButton => "[data-style-save]";

    protected override string RefusalMessage => "[data-style-save-block]";

    public override void VisitEveryMode(IRenderedComponent<IComponent> page)
    {
        Show(page, SharedStyleEditor.RendererMode);
        Show(page, SharedStyleEditor.MapLibreMode);
        Show(page, SharedStyleEditor.RendererMode);
    }

    public override void ChangeOneControl(IRenderedComponent<IComponent> page)
    {
        Show(page, SharedStyleEditor.RendererMode);
        var document = JsonNode.Parse(page.Find("[data-style-content]").GetAttribute("value")!)!;
        document["transparency"] = 35;
        page.Find("[data-style-content]").Input(document.ToJsonString());
    }

    private void Show(IRenderedComponent<IComponent> page, string mode)
    {
        page.Find("[data-style-mode]").Change(mode);
        page.WaitForState(() => !page.Find(SaveButton).HasAttribute("disabled"), Patience);
    }

    protected override IRenderedComponent<IComponent> Render(LiveConsole console) =>
        console.Render<StudioStyleEditorPage>(page => page.Add(component => component.StyleId, Layer.LayerName));
}
