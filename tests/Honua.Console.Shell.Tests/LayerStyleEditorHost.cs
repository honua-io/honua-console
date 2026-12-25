using System.Text.Json.Nodes;
using Bunit;
using Honua.Console.Shell.Components.Operate;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

namespace Honua.Console.Shell.Tests;

internal sealed class LayerStyleEditorHost : IDisposable
{
    private readonly BunitContext _context = new();
    private readonly BunitJSModuleInterop _inputValidity;
    private JSRuntimeInvocationHandler<string[]> _numberCheck;
    private readonly JSRuntimeInvocationHandler<bool> _emptiedCheck;
    private readonly SingleLayer _layer;
    private readonly Browser _browser;
    private readonly Lazy<IRenderedComponent<LayerStyleBuilderPanel>> _page;

    public LayerStyleEditorHost(JsonObject stored, string geometryType = "Polygon", IReadOnlyList<ConsoleLayerField>? fields = null)
    {
        _layer = new SingleLayer(stored.ToJsonString());
        _browser = new Browser(_context.JSInterop.JSRuntime);
        _context.Services.AddSingleton<IJSRuntime>(_browser);
        _context.Services.AddSingleton<IConsoleNotificationService, ConsoleNotificationService>();
        _context.Services.AddSingleton<IOperateLayerStyleOverrideDataSource>(_layer);
        _context.Services.AddSingleton<IStudioMapStyleCatalogDataSource>(new TestMapStyles());
        _inputValidity = _context.JSInterop.SetupModule("./_content/Honua.Console.Shell/input-validity.js");
        _numberCheck = PlanNumberCheck();
        AnswerNumberCheck();
        _emptiedCheck = _inputValidity.Setup<bool>("isEmptied", _ => true);
        _emptiedCheck.SetResult(true);
        _page = new(() => _context.Render<LayerStyleBuilderPanel>(parameters => parameters
            .Add(panel => panel.ResourceId, "res-parcels")
            .Add(panel => panel.GeometryType, geometryType)
            .Add(panel => panel.Fields, fields)));
    }

    // Rendered when it is first used, so that a test can set up a failure before.
    public IRenderedComponent<LayerStyleBuilderPanel> Page => _page.Value;

    public JsonObject ShownDrawing => JsonNode.Parse(Page.Find("[data-layer-style-drawing]").GetAttribute("value")!)!.AsObject();

    public IReadOnlyList<OperateLayerStyleOverrideEdit> Edits => _layer.Edits;

    public string? SelectedRenderer => Page.Find("[data-style-renderer-type][aria-checked=true]").GetAttribute("data-style-renderer-type");

    public void SelectRenderer(string type) => Page.Find($"[data-style-renderer-type={type}]").Click();

    public void AnswerNumberCheck(params string[] fieldsToCorrect) => _numberCheck.SetResult(fieldsToCorrect);

    public void FailNumberCheck() => _numberCheck.SetException(new JSException("The module failed."));

    public void ReportInvalidText() => _emptiedCheck.SetResult(false);

    public void FailScriptLoads() => _browser.FailsImports = true;

    public void RepairScriptLoads() => _browser.FailsImports = false;

    public void DelaySave() => _layer.SaveGate = new TaskCompletionSource();

    public void AnswerSave() => Page.InvokeAsync(() => _layer.SaveGate!.SetResult());

    public void DelayNumberCheck() => _numberCheck = PlanNumberCheck();

    public void TurnLabelsOn() => Page.Find("[data-style-labels-enabled]").Change(true);

    public void TurnLabelsOff() => Page.Find("[data-style-labels-enabled]").Change(false);

    public JsonObject Save()
    {
        Page.Find("[data-layer-style-save]").Click();
        return JsonNode.Parse(_layer.SavedDrawing)!.AsObject();
    }

    public void Dispose() => _context.Dispose();

    public static void AssertSameJson(JsonNode? expected, JsonNode? actual) =>
        Assert.True(JsonNode.DeepEquals(expected, actual), $"Expected: {expected}\nActual: {actual}");

    private JSRuntimeInvocationHandler<string[]> PlanNumberCheck() => _inputValidity.Setup<string[]>("fieldsToCorrect", _ => true);

    private sealed class Browser(IJSRuntime planned) : IJSRuntime
    {
        public bool FailsImports { get; set; }

#pragma warning disable BL0016
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => FailsImports && identifier == "import"
            ? throw new JSException("The script could not be loaded.")
            : planned.InvokeAsync<TValue>(identifier, args);

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
            InvokeAsync<TValue>(identifier, args);
#pragma warning restore BL0016
    }

    private sealed class SingleLayer(string drawing) : IOperateLayerStyleOverrideDataSource
    {
        public string SavedDrawing { get; private set; } = drawing;

        public List<OperateLayerStyleOverrideEdit> Edits { get; } = [];

        public TaskCompletionSource? SaveGate { get; set; }

        public Task<OperateLayerStyleOverrideView> GetOverridesAsync(string resourceId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new OperateLayerStyleOverrideView(resourceId, [new OperateLayerStyleOverride("9", "maui", "Parcels", DrawingInfoJson: drawing)]));

        public async Task<OperateLayerStyleOverrideSaveResult> SaveOverrideAsync(OperateLayerStyleOverrideEdit edit, CancellationToken cancellationToken = default)
        {
            Edits.Add(edit);
            SavedDrawing = edit.DrawingInfoJson ?? SavedDrawing;
            if (SaveGate is { } gate) await gate.Task;
            return new OperateLayerStyleOverrideSaveResult(true);
        }
    }
}
