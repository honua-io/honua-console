using System.Globalization;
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

    protected override IReadOnlyList<string> IdsInTheSavePath =>
        [Layer.LayerId.ToString(CultureInfo.InvariantCulture), Layer.ServiceName, Layer.ResourceId];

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
        page.Use("[data-filter-expression]", control => control.Input("floors > 1"));

    protected override IRenderedComponent<IComponent> Render(LiveConsole console) =>
        console.Render<OperateLayerFilterPage>(page => page.Add(component => component.ResourceId, Layer.ConsoleId));
}

internal sealed class LayerFieldsEditor : LayerEditor
{
    public override string Name => "Layer fields: alias, visibility and value list";

    public override IReadOnlyList<PageWrite> Covers =>
        Writes<LayerFieldsAndFilterPanel>("IConsoleLayerFieldsOperation.SetFieldsConfigurationAsync");

    public override IReadOnlyList<string> PathsTheChangeTouches => ["$.layer.schemaFields[2].alias"];

    public override SaveOutcome OutcomeOfAnUnchangedSave => SaveOutcome.NothingToSave;

    protected override string SaveButton => "[data-fields-save-all]";

    public override void ChangeOneControl(IRenderedComponent<IComponent> page) =>
        page.Use("[data-field-name='category'] [data-field-alias]", control => control.Input("Building type"));

    protected override IRenderedComponent<IComponent> Render(LiveConsole console) => RenderWorkbench(console, "fields");
}

internal sealed class LayerValueListEditor : LayerEditor
{
    public override string Name => "Layer field value list";

    public override IReadOnlyList<PageWrite> Covers =>
        Writes<LayerFieldsAndFilterPanel>("IConsoleLayerFieldsOperation.SetDomainAsync");

    public override IReadOnlyList<string> PathsTheChangeTouches => ["$.layer.schemaFields[2].domain.codedValues[0].name"];

    protected override string SaveButton => "[data-domain-save]";

    public override void ChangeOneControl(IRenderedComponent<IComponent> page) =>
        page.Use("[data-coded-label]", control => control.Change("Public school"));

    protected override IRenderedComponent<IComponent> Render(LiveConsole console)
    {
        var page = RenderWorkbench(console, "fields");
        page.Press("[data-field-domain-edit='category']");
        return page;
    }
}

internal sealed class LayerRelationshipsEditor : LayerEditor
{
    public override string Name => "Layer relationships";

    public override IReadOnlyList<PageWrite> Covers =>
        Writes<LayerRelationshipsPanel>("IConsoleLayerRelationshipsOperation.SetRelationshipsAsync");

    public override IReadOnlyList<string> PathsTheChangeTouches => ["$.layer.relationships[0].name"];

    protected override string SaveButton => "[data-rel-save]";

    public override void ChangeOneControl(IRenderedComponent<IComponent> page) =>
        page.Use("[data-rel-name]", control => control.Change("Yearly inspections"));

    protected override IRenderedComponent<IComponent> Render(LiveConsole console) => RenderWorkbench(console, "relationships");
}

internal sealed class LayerSettingsEditor : LayerEditor
{
    public override string Name => "Layer settings";

    public override IReadOnlyList<PageWrite> Covers =>
        Writes<LayerSettingsPanel>("IConsoleLayerMetadataOperation.SetEditingAsync");

    public override IReadOnlyList<string> PathsTheChangeTouches => ["$.layer.display.minScale"];

    public override SaveOutcome OutcomeOfAnUnchangedSave => SaveOutcome.NothingToSave;

    // The page shows a refused number in the same place.
    protected override string NothingToSaveMessage => "[data-settings-not-saved]";

    protected override string NothingToSaveText => "There are no changes to save.";

    protected override string SaveButton => "[data-settings-save]";

    public override void ChangeOneControl(IRenderedComponent<IComponent> page) =>
        page.Use("[data-settings-min-scale]", control => control.Change("90000"));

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
        page.Press("[data-style-renderer-type='simple']");
        page.Press("[data-style-renderer-type='classBreaks']");
        page.Press("[data-style-renderer-type='uniqueValue']");
        page.Use("[data-style-labels-enabled]", control => control.Change(false));
        page.Use("[data-style-labels-enabled]", control => control.Change(true));
    }

    public override void ChangeOneControl(IRenderedComponent<IComponent> page) =>
        page.Use("[data-style-label-size]", control => control.Change("14"));

    protected override IRenderedComponent<IComponent> Render(LiveConsole console) => RenderWorkbench(console, "style");
}

internal sealed class LayerDiscoveryEditor : LayerEditor
{
    public override string Name => "Discovery metadata and custom fields";

    public override IReadOnlyList<PageWrite> Covers =>
        Writes<DiscoveryMetadataEditor>("IHonuaDiscoveryMetadataClient.UpdateDiscoveryAsync");

    public override IReadOnlyList<string> PathsTheChangeTouches => ["$.layer.metadata.customFields.review_year"];

    public override IReadOnlyList<AllowedDifference> AllowedDifferences =>
    [
        .. base.AllowedDifferences,
        .. new[] { "$.layer.metadata.updatedAt", "$.publications[0].metadata.updatedAt", "$.publications[1].metadata.updatedAt" }
            .Select(path => new AllowedDifference(path, "A newer server records when discovery metadata was last saved."))
    ];

    protected override string SaveButton => "[data-discovery-save]";

    protected override string RefusalMessage => "[data-discovery-validation-error]";

    public override void ChangeOneControl(IRenderedComponent<IComponent> page) =>
        page.Use("[data-discovery-custom='review_year']", control => control.Change("2027"));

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
        page.Use("[data-allow-anonymous]", control => control.Change(false));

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
        page.Use("[data-protocol='Wfs20']", control => control.Change(false));

    protected override IRenderedComponent<IComponent> Render(LiveConsole console) =>
        console.Render<OperateServiceDetailPage>(page => page.Add(component => component.ServiceName, Layer.ServiceName));
}
