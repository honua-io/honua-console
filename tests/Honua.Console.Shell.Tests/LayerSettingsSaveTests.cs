using System.Net;
using System.Text.Json.Nodes;
using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.Shell.Tests;

public sealed class LayerSettingsSaveTests
{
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
        using var settings = new SettingsPage(SettingsServer.AllSettings);

        settings.Panel.Find(control).Change(value);
        settings.Save();

        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(sent), JsonNode.Parse(settings.Server.SentBodies.Single())), settings.Server.SentBodies.Single());
    }

    [Fact]
    public void AnEditingChangeNextToAScaleChangeSendsNoOtherEditingMember()
    {
        using var settings = new SettingsPage(SettingsServer.AllSettings);

        settings.Panel.Find("[data-settings-min-scale]").Change("75000");
        settings.Panel.Find("[data-editing-update]").Change(true);
        settings.Save();

        var editing = JsonNode.Parse(settings.Server.SentBodies.Single())!["editing"]!;
        Assert.Equal("""{"update":true}""", editing.ToJsonString());
    }

    [Fact]
    public void WithoutAChangeNothingIsSent()
    {
        using var settings = new SettingsPage(SettingsServer.AllSettings);

        settings.Save();

        Assert.Equal("There are no changes to save.", settings.NotSaved);
        Assert.Empty(settings.Server.SentBodies);
    }

    [Fact]
    public void AScaleThatIsNotANumberIsNotSaved()
    {
        using var settings = new SettingsPage(SettingsServer.AllSettings);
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
        using var settings = new SettingsPage(SettingsServer.AllSettings);
        settings.Panel.Find("[data-settings-time-field]").Change("");

        settings.Save();

        Assert.Contains("Choose a time field", settings.NotSaved, StringComparison.Ordinal);
        Assert.Empty(settings.Server.SentBodies);
    }

    [Fact]
    public void TurningTimeAwareOffAndOnKeepsTheStoredTimeField()
    {
        using var settings = new SettingsPage(SettingsServer.AllSettings.Replace("\"started\"", "\"ended\"", StringComparison.Ordinal));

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

        var read = await server.CreateOperation().GetSettingsAsync(new(41, "maui", new ServiceLayerIndex(5)));

        Assert.Equal((5d, "ended", "vehicle"), (read.MinScale!.Value, read.EndTimeField, read.TrackIdField));
    }

    [Theory]
    [InlineData("""{ "success": false, "message": "minScale must not be negative" }""", "Rejected", "minScale must not be negative")]
    [InlineData(null, ConsoleWriteOutcome.UnverifiedState, "The stored values have been read again since.")]
    [InlineData("", ConsoleWriteOutcome.UnverifiedState, "The stored values have been read again since.")]
    [InlineData("<html></html>", ConsoleWriteOutcome.UnverifiedState, "The stored values have been read again since.")]
    public void AnAnswerThatDoesNotConfirmTheSaveIsNotASuccess(string? answer, string state, string detail)
    {
        using var settings = new SettingsPage(SettingsServer.AllSettings);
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
        using var settings = new SettingsPage(SettingsServer.AllSettings);
        settings.LoseTheAnswerOfUpdatesAllowed();

        settings.Panel.Find("[data-editing-update]").Change(false);
        settings.Server.SaveAnswer = SettingsServer.Confirmed;
        settings.Save();

        Assert.False(settings.Server.LastSentUpdate);
        Assert.DoesNotContain(ConsoleWriteOutcome.UnverifiedState, settings.Result, StringComparison.Ordinal);
    }

    [Fact]
    public void AnUnansweredSaveIsComparedWithTheSettingsReadAfterIt()
    {
        using var settings = new SettingsPage(SettingsServer.AllSettings);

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
        using var settings = new SettingsPage(SettingsServer.AllSettings);
        settings.Server.MetadataStatus = settings.Server.DisplayStatus = HttpStatusCode.BadGateway;
        settings.LoseTheAnswerOfUpdatesAllowed();
        settings.Panel.Find("[data-editing-update]").Change(false);

        settings.Save();

        Assert.Contains("could not be read again", settings.NotSaved, StringComparison.Ordinal);
        Assert.Contains(ConsoleWriteOutcome.UnverifiedDetail, settings.Result, StringComparison.Ordinal);
        Assert.Single(settings.Server.SentBodies);

        settings.Server.MetadataStatus = settings.Server.DisplayStatus = HttpStatusCode.OK;
        settings.Server.SaveAnswer = SettingsServer.Confirmed;
        settings.Save();

        Assert.False(settings.Server.LastSentUpdate);
        Assert.Empty(settings.Panel.FindAll("[data-settings-not-saved]"));
    }

    [Fact]
    public void TheReasonThatNothingWasSentGoesAwayWithThatReason()
    {
        using var settings = new SettingsPage(SettingsServer.AllSettings);
        settings.Save();

        settings.Panel.Find("[data-editing-update]").Change(true);

        Assert.Empty(settings.Panel.FindAll("[data-settings-not-saved]"));

        settings.Panel.Find("[data-settings-time-field]").Change("");
        settings.Save();
        settings.Panel.Find("[data-settings-time-field]").Change("ended");

        Assert.Empty(settings.Panel.FindAll("[data-settings-not-saved]"));
    }

    [Theory]
    [InlineData(HttpStatusCode.RequestTimeout)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.GatewayTimeout)]
    public void AGatewayErrorDoesNotSayThatTheSaveWasRejected(HttpStatusCode status)
    {
        using var settings = new SettingsPage(SettingsServer.AllSettings);
        settings.Server.SaveStatus = status;

        settings.Panel.Find("[data-settings-min-scale]").Change("75000");
        settings.Save();

        Assert.Contains(ConsoleWriteOutcome.UnverifiedState, settings.Result, StringComparison.Ordinal);
    }

    [Fact]
    public async Task APanelThatWasClosedReportsNoCount()
    {
        using var settings = new SettingsPage(SettingsServer.AllSettings);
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
        using var settings = new SettingsPage(SettingsServer.AllSettings);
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

    [Fact]
    public void ANumberTypedRightBeforeTheSaveIsSent()
    {
        using var settings = new SettingsPage(SettingsServer.AllSettings);
        settings.Panel.Find("[data-settings-min-scale]").Input("75000");

        settings.Save();

        Assert.Equal("""{"display":{"minScale":75000}}""", Assert.Single(settings.Server.SentBodies));
    }

    [Fact]
    public void TheRequestToSaveAgainGoesAwayWithTheLastChange()
    {
        using var settings = new SettingsPage(SettingsServer.AllSettings);
        StartASaveThatReadsFirst(settings);
        settings.Panel.Find("[data-settings-max-scale]").Change("100");
        settings.Server.HeldRead!.SetResult();
        settings.Panel.WaitForElement("[data-settings-not-saved]");

        settings.Panel.Find("[data-settings-min-scale]").Change("50000");
        settings.Panel.Find("[data-settings-max-scale]").Change("500");

        settings.Panel.WaitForAssertion(() => Assert.Equal(0, settings.UnsavedCount));
        Assert.Empty(settings.Panel.FindAll("[data-settings-not-saved]"));
    }

    [Fact]
    public void OnlyTextThatIsNotANumberIsNotSentAsAnEmptyChange()
    {
        using var settings = new SettingsPage(SettingsServer.AllSettings);
        StartASaveThatReadsFirst(settings);
        settings.Browser.ReportInvalidText("max-scale");
        settings.Panel.Find("[data-settings-max-scale]").Input("");
        settings.Panel.Find("[data-settings-max-scale]").Blur();
        settings.Server.Stored = settings.Server.Stored.Replace("50000", "75000", StringComparison.Ordinal);

        settings.Server.HeldRead!.SetResult();

        settings.Panel.WaitForAssertion(() => Assert.Equal("There are no changes to save.", settings.NotSaved));
        Assert.Single(settings.Server.SentBodies);
    }

    // An earlier save of the smallest scale was not answered, so the next one waits for a read.
    private static void StartASaveThatReadsFirst(SettingsPage settings)
    {
        settings.Server.SaveAnswer = null;
        settings.Server.MetadataStatus = settings.Server.DisplayStatus = HttpStatusCode.NotFound;
        settings.Panel.Find("[data-settings-min-scale]").Change("75000");
        settings.Save();
        settings.Server.SaveAnswer = SettingsServer.Confirmed;
        settings.Server.AnswersReads();
        settings.Server.HeldRead = new();
        settings.Panel.Find("[data-settings-save]").Click();
    }

    [Fact]
    public void AnEditMadeWhileTheSettingsAreReadIsNotSent()
    {
        using var settings = new SettingsPage(SettingsServer.AllSettings);
        StartASaveThatReadsFirst(settings);

        settings.Panel.Find("[data-settings-max-scale]").Change("100");
        settings.Server.HeldRead!.SetResult();

        settings.Panel.WaitForAssertion(() => Assert.Equal("Nothing was saved. The entries changed before the save was sent. Save again.", settings.NotSaved));
        Assert.Single(settings.Server.SentBodies);
        Assert.Equal(2, settings.UnsavedCount);

        settings.Save();

        Assert.Equal("""{"display":{"minScale":75000,"maxScale":100}}""", settings.Server.SentBodies[^1]);
    }
}
