using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Components.Operate;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Honua.Console.TestSupport;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Tests;

public sealed class LayerSettingsSaveTests
{
    private const string Stored = """
        { "success": true, "data": {
            "editingPolicy": { "allowCreate": true, "allowUpdate": false, "allowDelete": false, "supportsAttachments": true, "globalIdField": "globalid" },
            "display": { "minScale": 50000, "maxScale": 500, "displayField": "name" },
            "timeInfo": { "startTimeField": "started", "endTimeField": "ended", "trackIdField": "vehicle" } } }
        """;

    private const string Confirmed = """{ "success": true, "data": { "display": {} } }""";

    private const string OnlyTimeInfo = """{ "success": true, "data": { "timeInfo": { "endTimeField": "ended", "trackIdField": "vehicle" } } }""";

    private const string DisplayWithoutTimeFields = """{ "success": true, "data": { "minScale": 5, "timeInfo": {} } }""";

    [Theory]
    [InlineData("[data-settings-min-scale]", "75000", """{"display":{"minScale":75000}}""")]
    [InlineData("[data-settings-max-scale]", "", """{"display":{"clearMaxScale":true}}""")]
    [InlineData("[data-settings-end-time-field]", "started", """{"timeInfo":{"endTimeField":"started"}}""")]
    [InlineData("[data-settings-end-time-field]", "", """{"timeInfo":{"endTimeField":""}}""")]
    [InlineData("[data-settings-track-field]", "name", """{"timeInfo":{"trackIdField":"name"}}""")]
    [InlineData("[data-settings-time-field]", "ended", """{"timeInfo":{"startTimeField":"ended"}}""")]
    [InlineData("[data-editing-globalid-select]", "", """{"editing":{"globalIdField":"","supportsAttachments":null,"create":null,"update":null,"delete":null}}""")]
    public void OnlyTheChangedSettingIsSent(string control, string value, string sent)
    {
        using var settings = new SettingsPage(Stored);

        settings.Panel.Find(control).Change(value);
        settings.Save();

        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(sent), JsonNode.Parse(settings.Server.SentBodies.Single())), settings.Server.SentBodies.Single());
    }

    [Fact]
    public void AnEditingChangeNextToAScaleChangeSendsNoOtherEditingMember()
    {
        using var settings = new SettingsPage(Stored);

        settings.Panel.Find("[data-settings-min-scale]").Change("75000");
        settings.Panel.Find("[data-editing-update]").Change(true);
        settings.Save();

        var editing = JsonNode.Parse(settings.Server.SentBodies.Single())!["editing"]!;
        Assert.Equal("""{"update":true}""", editing.ToJsonString());
    }

    [Fact]
    public void WithoutAChangeNothingIsSent()
    {
        using var settings = new SettingsPage(Stored);

        settings.Save();

        Assert.Equal("There are no changes to save.", settings.NotSaved);
        Assert.Empty(settings.Server.SentBodies);
    }

    [Fact]
    public void AScaleThatIsNotANumberIsNotSaved()
    {
        using var settings = new SettingsPage(Stored);
        settings.Panel.Find("[data-editing-update]").Change(true);
        settings.Browser.ReportInvalidText("min-scale");
        settings.Panel.Find("[data-settings-min-scale]").Input("");

        settings.Save();

        Assert.Equal("Nothing was saved. Correct the marked number fields.", settings.NotSaved);
        Assert.NotNull(settings.Panel.Find("[data-number-input-error=min-scale]"));
        Assert.Empty(settings.Server.SentBodies);
    }

    [Fact]
    public void ATimeAwareLayerWithoutATimeFieldIsNotSaved()
    {
        using var settings = new SettingsPage(Stored);
        settings.Panel.Find("[data-settings-time-field]").Change("");

        settings.Save();

        Assert.Contains("Choose a time field", settings.NotSaved, StringComparison.Ordinal);
        Assert.Empty(settings.Server.SentBodies);
    }

    [Fact]
    public void TurningTimeAwareOffAndOnKeepsTheStoredTimeField()
    {
        using var settings = new SettingsPage(Stored.Replace("\"started\"", "\"ended\"", StringComparison.Ordinal));

        settings.Panel.Find("[data-settings-time-aware]").Change(false);
        settings.Panel.Find("[data-settings-time-aware]").Change(true);
        settings.Save();

        Assert.Equal("There are no changes to save.", settings.NotSaved);
    }

    [Fact]
    public void SettingsThatWereNotReadAreNotShownAsEmpty()
    {
        using var settings = new SettingsPage("{}", HttpStatusCode.NotFound);

        Assert.Contains("could not be read", settings.Panel.Find("[data-settings-display-unread]").TextContent, StringComparison.Ordinal);
        Assert.Equal("(unchanged)", settings.Panel.Find("[data-settings-min-scale]").GetAttribute("placeholder"));
        Assert.Equal("(unchanged)", settings.Panel.Find("[data-editing-globalid-select] option").TextContent);
    }

    [Fact]
    public async Task TheDisplayRouteDoesNotReplaceTheTimeFieldsOfTheService()
    {
        var server = new SettingsServer(OnlyTimeInfo) { StoredDisplay = DisplayWithoutTimeFields };

        var read = await Operation(server).GetSettingsAsync(new(41, "maui", new ServiceLayerIndex(5)));

        Assert.Equal((5d, "ended", "vehicle"), (read.MinScale!.Value, read.EndTimeField, read.TrackIdField));
    }

    [Theory]
    [InlineData("""{ "success": false, "message": "minScale must not be negative" }""", "Rejected", "minScale must not be negative")]
    [InlineData(null, ConsoleWriteOutcome.UnverifiedState, "The stored values have been read again since.")]
    public void AnAnswerThatDoesNotConfirmTheSaveIsNotASuccess(string? answer, string state, string detail)
    {
        using var settings = new SettingsPage(Stored);
        settings.Server.SaveAnswer = answer;

        settings.Panel.Find("[data-settings-min-scale]").Change("-1");
        settings.Save();

        var result = settings.Panel.Find("[data-settings-result]");
        Assert.Contains("console-state-danger", result.ClassList);
        Assert.Contains(state, result.TextContent, StringComparison.Ordinal);
        Assert.Contains(detail, result.TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void RevertingAChangeWhoseSaveWasNotAnsweredIsSent()
    {
        using var settings = new SettingsPage(Stored);
        settings.LoseTheAnswerOfUpdatesAllowed();

        settings.Panel.Find("[data-editing-update]").Change(false);
        settings.Server.SaveAnswer = Confirmed;
        settings.Save();

        Assert.False(settings.Server.LastSentUpdate);
        Assert.DoesNotContain(ConsoleWriteOutcome.UnverifiedState, settings.Result, StringComparison.Ordinal);
    }

    [Fact]
    public void AnUnansweredSaveIsComparedWithTheSettingsReadAfterIt()
    {
        using var settings = new SettingsPage(Stored);

        settings.LoseTheAnswerOfUpdatesAllowed();

        Assert.Contains("have been read again since", settings.Result, StringComparison.Ordinal);
        Assert.Equal(0, settings.UnsavedCount);
        settings.Save();
        Assert.Equal("There are no changes to save.", settings.NotSaved);
        Assert.Single(settings.Server.SentBodies);
    }

    [Fact]
    public void AfterAnUnansweredSaveNothingIsSentUntilTheSettingsAreReadAgain()
    {
        using var settings = new SettingsPage(Stored);
        settings.Server.MetadataStatus = settings.Server.DisplayStatus = HttpStatusCode.BadGateway;
        settings.LoseTheAnswerOfUpdatesAllowed();
        settings.Panel.Find("[data-editing-update]").Change(false);

        settings.Save();

        Assert.Contains("could not be read again", settings.NotSaved, StringComparison.Ordinal);
        Assert.Contains(ConsoleWriteOutcome.UnverifiedDetail, settings.Result, StringComparison.Ordinal);
        Assert.Single(settings.Server.SentBodies);

        settings.Server.MetadataStatus = settings.Server.DisplayStatus = HttpStatusCode.OK;
        settings.Server.SaveAnswer = Confirmed;
        settings.Save();

        Assert.False(settings.Server.LastSentUpdate);
        Assert.Empty(settings.Panel.FindAll("[data-settings-not-saved]"));
    }

    [Fact]
    public void TheReasonThatNothingWasSentGoesAwayWithThatReason()
    {
        using var settings = new SettingsPage(Stored);
        settings.Save();

        settings.Panel.Find("[data-editing-update]").Change(true);

        Assert.Empty(settings.Panel.FindAll("[data-settings-not-saved]"));

        settings.Panel.Find("[data-settings-time-field]").Change("");
        settings.Save();
        settings.Panel.Find("[data-settings-time-field]").Change("ended");

        Assert.Empty(settings.Panel.FindAll("[data-settings-not-saved]"));
    }

    [Theory]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.GatewayTimeout)]
    public void AGatewayErrorDoesNotSayThatTheSaveWasRejected(HttpStatusCode status)
    {
        using var settings = new SettingsPage(Stored);
        settings.Server.SaveStatus = status;

        settings.Panel.Find("[data-settings-min-scale]").Change("75000");
        settings.Save();

        Assert.Contains(ConsoleWriteOutcome.UnverifiedState, settings.Result, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("[data-editing-update]", "true")]
    [InlineData("[data-editing-globalid-select]", "globalid")]
    [InlineData("[data-settings-display-field]", "name")]
    [InlineData("[data-settings-min-scale]", "75000")]
    [InlineData("[data-settings-max-scale]", "500")]
    public void ASettingThatWasNotReadAndIsSetBackCountsAsNoChange(string control, string value)
    {
        using var settings = new SettingsPage("{}", HttpStatusCode.NotFound);
        settings.Server.SaveAnswer = Confirmed;
        settings.Panel.Find(control).Change(value);
        settings.Save();

        settings.Panel.Find(control).Change("");

        Assert.Equal(0, settings.UnsavedCount);
        settings.Save();
        Assert.Equal("There are no changes to save.", settings.NotSaved);
        Assert.Single(settings.Server.SentBodies);
    }

    [Fact]
    public async Task APanelThatWasClosedReportsNoCount()
    {
        using var settings = new SettingsPage(Stored);
        settings.Browser.ReportInvalidText("min-scale");
        settings.Panel.Find("[data-settings-min-scale]").Input("");
        settings.Panel.Find("[data-settings-min-scale]").Blur();
        Assert.Equal(1, settings.UnsavedCount);

        await settings.CloseAsync();

        Assert.Equal(1, settings.UnsavedCount);
    }

    [Fact]
    public void ResetRemovesTextThatIsNotANumber()
    {
        using var settings = new SettingsPage(Stored);
        settings.Browser.ReportInvalidText("min-scale");
        var typedInto = settings.Panel.FindComponents<ClearableNumberInput>()[0].Instance;
        settings.Panel.Find("[data-settings-min-scale]").Input("");
        settings.Panel.Find("[data-settings-min-scale]").Blur();
        Assert.Equal(1, settings.UnsavedCount);

        settings.Panel.Find("[data-settings-reset]").Click();

        Assert.NotSame(typedInto, settings.Panel.FindComponents<ClearableNumberInput>()[0].Instance);
        Assert.Equal("50000", settings.Panel.Find("[data-settings-min-scale]").GetAttribute("value"));
        Assert.Equal(0, settings.UnsavedCount);
        Assert.True(settings.Panel.Find("[data-settings-reset]").HasAttribute("disabled"));
    }

    private static HonuaServerConsoleLayerMetadataOperation Operation(SettingsServer server)
    {
        var address = new Uri("https://honua.test");
        var client = new HttpClient(server) { BaseAddress = address };
        return new(new HonuaAdminOperateHttpClient(client, new HonuaAdminOperateClientOptions(address, "test-key")), client);
    }

    private sealed class SettingsPage : IDisposable
    {
        private readonly BunitContext _context = new();

        public SettingsPage(string stored, HttpStatusCode readStatus = HttpStatusCode.OK)
        {
            Server = new(stored) { MetadataStatus = readStatus, DisplayStatus = readStatus };
            Browser = new(_context);
            _context.Services.AddSingleton<IConsoleNotificationService, ConsoleNotificationService>();
            _context.Services.AddSingleton<IConsoleLayerMetadataOperation>(Operation(Server));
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

    private sealed class SettingsServer(string stored) : HttpMessageHandler
    {
        public HttpStatusCode MetadataStatus { get; set; } = HttpStatusCode.OK;

        public HttpStatusCode SaveStatus { get; set; } = HttpStatusCode.OK;

        public HttpStatusCode DisplayStatus { get; set; } = HttpStatusCode.OK;

        public string Stored { get; set; } = stored;

        // Null answers the display route like the service route.
        public string? StoredDisplay { get; init; }

        // Null loses the answer.
        public string? SaveAnswer { get; set; } = Confirmed;

        public List<string> SentBodies { get; } = [];

        public bool? LastSentUpdate => (bool?)JsonNode.Parse(SentBodies[^1])!["editing"]!["update"];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Get)
            {
                var isDisplay = request.RequestUri!.AbsolutePath.EndsWith("/display", StringComparison.Ordinal);
                return isDisplay ? Json(DisplayStatus, StoredDisplay ?? Stored) : Json(MetadataStatus, Stored);
            }

            SentBodies.Add(await request.Content!.ReadAsStringAsync(cancellationToken));
            return Json(SaveStatus, SaveAnswer ?? throw new HttpRequestException("The connection was closed."));
        }

        private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
            new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }
}
