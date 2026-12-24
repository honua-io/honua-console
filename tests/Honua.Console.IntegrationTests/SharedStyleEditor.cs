using System.Text.Json.Nodes;
using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

internal static class SharedStyleEditor
{
    public const string RendererMode = "Esri";
    public const string MapLibreMode = "MapLibre";
    public const string FillControl = "data-style-visual-fill";
    public const string StrokeControl = "data-style-visual-stroke";
    public const string OpacityControl = "data-style-visual-opacity";
    public const string WidthControl = "data-style-visual-width";

    public static readonly string[] Controls = [FillControl, StrokeControl, OpacityControl, WidthControl];
    public static readonly string[] Presets = [.. new[] { "ocean", "forest", "amber", "slate", "coral" }.Select(id => $"data-style-preset='{id}'")];

    public static BunitContext Context(SharedStyleServer server)
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.JSInterop.SetupModule("./_content/Honua.Console.Shell/unsaved-changes-guard.js").Mode = JSRuntimeMode.Loose;
        context.Services.AddSingleton<IConsoleNotificationService, ConsoleNotificationService>();
        context.Services.AddSingleton<IStudioMapStyleCatalogDataSource>(new HonuaServerStudioMapStyleCatalogDataSource(
            new HonuaOgcStylesHttpClient(new HttpClient(server), new HonuaOgcStylesClientOptions(new Uri("https://server.example"), AuthorityBindingSupported: true)),
            new SingleOperatorValidator()));
        var admin = new HonuaAdminOperateHttpClient(new HttpClient(server), new HonuaAdminOperateClientOptions(new Uri("https://server.example"), "test-key"));
        context.Services.AddSingleton<IHonuaAdminOperateClient>(admin);
        context.Services.AddSingleton<IOperateLayerStyleOverrideDataSource>(new ServerOperateLayerStyleOverrideDataSource(
            new DatasetDataSource(layers: [new(3, "Parcels", "Polygon", SharedStyleServer.ConsoleLayerId, "Parcels")]),
            admin));
        return context;
    }

    public static IRenderedComponent<StudioStyleEditorPage> Open(BunitContext context, string styleId, string mode)
    {
        var page = context.Render<StudioStyleEditorPage>(parameters => parameters.Add(component => component.StyleId, styleId));
        page.Find("[data-style-mode]").Change(mode);
        page.WaitForAssertion(() => Assert.False(page.Find("[data-style-save]").HasAttribute("disabled")));
        return page;
    }

    public static JsonObject Document(IRenderedComponent<StudioStyleEditorPage> page) =>
        JsonNode.Parse(page.Find("[data-style-content]").GetAttribute("value")!)!.AsObject();

    // Uses a control the way a person can: a control that is switched off cannot be moved.
    public static void Use(IRenderedComponent<StudioStyleEditorPage> page, string control)
    {
        var element = page.Find($"[{control}]");
        if (element.HasAttribute("disabled"))
        {
            return;
        }

        if (control.StartsWith("data-style-preset", StringComparison.Ordinal))
        {
            element.Click();
        }
        else
        {
            element.Change(ValueFor(control));
        }
    }

    public static string ValueFor(string control) => control switch
    {
        OpacityControl => "0.25",
        WidthControl => "4.5",
        _ => "#abcdef"
    };

    public static void AssertSameJson(JsonNode? expected, JsonNode? actual) =>
        Assert.True(JsonNode.DeepEquals(expected, actual), $"Expected: {expected}\nActual: {actual}");
}
