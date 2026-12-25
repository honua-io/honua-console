using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Components.Operate;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Honua.Console.TestSupport;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Tests;

internal sealed class SettingsPage : IDisposable
{
    private readonly BunitContext _context = new();

    public SettingsPage(string stored, HttpStatusCode readStatus = HttpStatusCode.OK)
    {
        Server = new(stored) { MetadataStatus = readStatus, DisplayStatus = readStatus };
        Browser = new(_context);
        _context.Services.AddSingleton<IConsoleNotificationService, ConsoleNotificationService>();
        _context.Services.AddSingleton<IConsoleLayerMetadataOperation>(Server.CreateOperation());
        var layer = new OperateServiceLayer(41, "Vehicles", "Point", "conn-1-layer-5", "vehicles") { ServiceLayerIndex = new ServiceLayerIndex(5) };
        var service = new OperateServiceDetail("maui", "maui", "FeatureServer", "Running", "honua-server", [layer], [], []);
        Panel = _context.Render<LayerSettingsPanel>(parameters => parameters
            .Add(panel => panel.Exposures, [new OperateLayerExposure(service, layer)])
            .Add(panel => panel.UnsavedCountChanged, count => UnsavedCount = count)
            .Add(panel => panel.Fields, [Field("started", "timestamp"), Field("ended", "timestamp"), Field("vehicle"), Field("name"), Field("globalid", "uuid")]));
        Panel.WaitForElement("[data-settings-save]");
    }

    public SettingsServer Server { get; }

    public NumberCheckInterop Browser { get; }

    public IRenderedComponent<LayerSettingsPanel> Panel { get; }

    public int UnsavedCount { get; private set; }

    public string Result => Panel.Find("[data-settings-result]").TextContent;

    // What the control shows, "true" or "false" for a checkbox.
    public string? Shown(string control)
    {
        var element = Panel.Find(control);
        return element.GetAttribute("type") == "checkbox" ? (element.HasAttribute("checked") ? "true" : "false") : element.GetAttribute("value");
    }

    public string NotSaved => Panel.Find("[data-settings-not-saved]").TextContent;

    public void Save()
    {
        Panel.Find("[data-settings-save]").Click();
        Panel.WaitForElement("[data-settings-result], [data-settings-not-saved]");
    }

    // The server stores the change, and its answer does not arrive.
    public void LoseTheAnswerOfUpdatesAllowed()
    {
        Server.SaveAnswer = null;
        Server.Stored = Server.Stored.Replace("\"allowUpdate\": false", "\"allowUpdate\": true", StringComparison.Ordinal);
        Panel.Find("[data-editing-update]").Change(true);
        Save();
    }

    public Task CloseAsync() => _context.DisposeComponentsAsync();

    public void Dispose() => _context.Dispose();

    private static ConsoleLayerField Field(string name, string type = "string") => new() { Name = name, Type = type };
}

internal sealed class SettingsServer(string stored) : HttpMessageHandler
{
    public const string AllSettings = """
        { "success": true, "data": {
            "editingPolicy": { "allowCreate": true, "allowUpdate": false, "allowDelete": false, "supportsAttachments": true, "globalIdField": "globalid" },
            "display": { "minScale": 50000, "maxScale": 500, "displayField": "name" },
            "timeInfo": { "startTimeField": "started", "endTimeField": "ended", "trackIdField": "vehicle" } } }
        """;

    public const string Confirmed = """{ "success": true, "data": { "display": {} } }""";

    public HttpStatusCode MetadataStatus { get; set; } = HttpStatusCode.OK;

    public HttpStatusCode SaveStatus { get; set; } = HttpStatusCode.OK;

    public HttpStatusCode DisplayStatus { get; set; } = HttpStatusCode.OK;

    public string Stored { get; set; } = stored;

    // Null answers the display route like the service route.
    public string? StoredDisplay { get; init; }

    // Null loses the answer.
    public string? SaveAnswer { get; set; } = Confirmed;

    // While set, reads wait for it.
    public TaskCompletionSource? HeldRead { get; set; }

    public List<string> SentBodies { get; } = [];

    public bool? LastSentUpdate => (bool?)JsonNode.Parse(SentBodies[^1])!["editing"]!["update"];

    public void AnswersReads() => MetadataStatus = DisplayStatus = HttpStatusCode.OK;

    public HonuaServerConsoleLayerMetadataOperation CreateOperation()
    {
        var address = new Uri("https://honua.test");
        var client = new HttpClient(this) { BaseAddress = address };
        return new(new HonuaAdminOperateHttpClient(client, new HonuaAdminOperateClientOptions(address, "test-key")), client);
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.Method == HttpMethod.Get)
        {
            if (HeldRead is { } held) await held.Task;
            var isDisplay = request.RequestUri!.AbsolutePath.EndsWith("/display", StringComparison.Ordinal);
            return isDisplay ? Json(DisplayStatus, StoredDisplay ?? Stored) : Json(MetadataStatus, Stored);
        }

        SentBodies.Add(await request.Content!.ReadAsStringAsync(cancellationToken));
        return Json(SaveStatus, SaveAnswer ?? throw new HttpRequestException("The connection was closed."));
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
}
