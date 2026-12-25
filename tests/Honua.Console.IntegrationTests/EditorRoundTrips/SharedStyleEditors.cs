using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Bunit;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Components.Operate;
using Honua.Console.Shell.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests.EditorRoundTrips;

internal abstract class SharedStylePageEditor : StoredDocumentEditor
{
    protected const string StylesPath = "/ogc/styles";

    public override IReadOnlyList<PageWrite> Covers =>
        Writes<StudioStyleEditorPage>("IStudioMapStyleCatalogDataSource.SaveStylesheetBoundAsync");

    protected abstract string StyleId { get; }

    protected override IReadOnlyList<string> IdsInTheSavePath => [StyleId];

    protected override string SaveButton => "[data-style-save]";

    public override Task<JsonNode> ReadAsync() => Server.GetAsync($"{StylesPath}/{StyleId}");

    protected JsonNode ShownDocument(IRenderedComponent<IComponent> page)
    {
        page.Await($"{SaveButton}:not([disabled])");
        return JsonNode.Parse(page.Find("[data-style-content]").GetAttribute("value")!)!;
    }

    protected override IRenderedComponent<IComponent> Render(LiveConsole console) =>
        console.Render<StudioStyleEditorPage>(page => page.Add(component => component.StyleId, StyleId));

    protected void Show(IRenderedComponent<IComponent> page, string mode)
    {
        page.Use("[data-style-mode]", control => control.Change(mode));
        page.Await($"{SaveButton}:not([disabled])");
    }

    protected async Task CreateCatalogStyleAsync()
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, StylesPath) { Headers = { { "X-Style-Id", StyleId } } };
        request.Content = JsonContent.Create(JsonNode.Parse("""
            {"version":8,"name":"City","metadata":{"author":"Roads"},"glyphs":"https://example.org/fonts/{fontstack}/{range}.pbf",
             "sources":{"city":{"type":"vector","tiles":["https://example.org/city/{z}/{x}/{y}.pbf"],"minzoom":3,"maxzoom":16}},
             "layers":[
               {"id":"places","type":"circle","source":"city","source-layer":"places","minzoom":4,"maxzoom":18,"filter":["==",["get","kind"],"school"],"paint":{"circle-color":"#c81e1e","circle-radius":6}},
               {"id":"districts","type":"fill","source":"city","source-layer":"districts","paint":{"fill-color":"#336699","fill-opacity":0.4}},
               {"id":"names","type":"symbol","source":"city","source-layer":"places","minzoom":9,"layout":{"text-field":["get","name"],"text-size":12},"paint":{"text-color":"#111111","text-halo-width":1}}]}
            """));
        var (status, answer) = await Server.TrySendAsync(request);
        Assert.True(status == 201, $"The style was not created: {status} {answer?.ToJsonString()}");
    }
}

internal abstract class SharedStyleRendererEditor : SharedStylePageEditor
{
    public override SaveOutcome OutcomeOfAnUnchangedSave => SaveOutcome.Refused;

    public override SaveOutcome OutcomeOfTheChange => SaveOutcome.Refused;

    public override IReadOnlyList<string> PathsTheChangeTouches => [];

    protected override string RefusalMessage => "[data-style-save-losses]";

    public override void VisitEveryMode(IRenderedComponent<IComponent> page)
    {
        Show(page, SharedStyleEditor.RendererMode);
        Show(page, SharedStyleEditor.MapLibreMode);
        Show(page, SharedStyleEditor.RendererMode);
    }

    public override void ChangeOneControl(IRenderedComponent<IComponent> page)
    {
        Show(page, SharedStyleEditor.RendererMode);
        var document = ShownDocument(page);
        document["transparency"] = 35;
        page.Use("[data-style-content]", control => control.Input(document.ToJsonString()));
    }
}

// The layer has drawing settings of its own, which a save of its style would remove.
internal sealed class LayerStyleInRendererModeEditor : SharedStyleRendererEditor
{
    private SeededLayer _layer = null!;
    private string _styleId = string.Empty;

    public override string Name => "Style of a layer with its own drawing settings, in renderer mode";

    protected override string StyleId => _styleId;

    public override Task<JsonNode> ReadAsync() => _layer.ReadAsync();

    // A newer server names the style of a layer after the id of the layer, not after its name.
    protected override async Task SeedAsync()
    {
        _layer = await SeededLayer.CreateAsync(Server);
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{StylesPath}/{_layer.ResourceId}");
        var (status, _) = await Server.TrySendAsync(request);
        _styleId = status == 200 ? _layer.ResourceId : _layer.LayerName;
    }
}

// A renderer cannot hold labels, a second layer or zoom ranges.
internal sealed class CatalogStyleInRendererModeEditor : SharedStyleRendererEditor
{
    public override string Name => "Shared style with labels, extra layers and zoom ranges, in renderer mode";

    protected override string StyleId { get; } = $"round-trip-{Guid.NewGuid():N}";

    protected override Task SeedAsync() => CreateCatalogStyleAsync();
}

internal sealed class CatalogStyleInMapLibreModeEditor : SharedStylePageEditor
{
    public override string Name => "Shared style with labels, extra layers and zoom ranges, in MapLibre mode";

    public override IReadOnlyList<string> PathsTheChangeTouches => ["$.layers[0].paint.circle-radius"];

    protected override string StyleId { get; } = $"round-trip-{Guid.NewGuid():N}";

    protected override Task SeedAsync() => CreateCatalogStyleAsync();

    public override void VisitEveryMode(IRenderedComponent<IComponent> page)
    {
        Show(page, SharedStyleEditor.RendererMode);
        Show(page, SharedStyleEditor.MapLibreMode);
    }

    public override void ChangeOneControl(IRenderedComponent<IComponent> page)
    {
        var document = ShownDocument(page);
        document["layers"]![0]!["paint"]!["circle-radius"] = 9;
        page.Use("[data-style-content]", control => control.Input(document.ToJsonString()));
    }
}
