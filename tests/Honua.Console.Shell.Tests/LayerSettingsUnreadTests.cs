using System.Net;
using Bunit;

namespace Honua.Console.Shell.Tests;

public sealed class LayerSettingsUnreadTests
{
    [Theory]
    [InlineData("[data-editing-update]", "true")]
    [InlineData("[data-editing-globalid-select]", "globalid")]
    [InlineData("[data-settings-display-field]", "name")]
    [InlineData("[data-settings-min-scale]", "75000")]
    [InlineData("[data-settings-max-scale]", "500")]
    public void ASettingThatWasNotReadAndIsSetBackCountsAsNoChange(string control, string value)
    {
        using var settings = new SettingsPage(SettingsServer.AllSettings, HttpStatusCode.NotFound);
        settings.Server.SaveAnswer = SettingsServer.Confirmed;
        settings.Panel.Find(control).Change(value);
        settings.Save();

        settings.Panel.Find(control).Change("");

        Assert.Equal(0, settings.UnsavedCount);
        settings.Save();
        Assert.Equal("There are no changes to save.", settings.NotSaved);
        Assert.Single(settings.Server.SentBodies);
    }

    [Theory]
    [InlineData("[data-editing-create]", "false", "true")]
    [InlineData("[data-editing-globalid-select]", "name", "globalid")]
    [InlineData("[data-settings-display-field]", "vehicle", "name")]
    [InlineData("[data-settings-min-scale]", "75000", "50000")]
    [InlineData("[data-settings-max-scale]", "100", "500")]
    public void ASettingSetBackBeforeItWasReadTakesTheStoredValue(string control, string value, string stored)
    {
        using var settings = new SettingsPage(SettingsServer.AllSettings, HttpStatusCode.NotFound);
        settings.Server.SaveAnswer = null;
        settings.Panel.Find(control).Change(value);
        settings.Save();
        settings.Panel.Find(control).Change("");

        settings.Server.AnswersReads();
        settings.Save();

        Assert.Equal("There are no changes to save.", settings.NotSaved);
        Assert.Single(settings.Server.SentBodies);
        Assert.Equal(stored, settings.Shown(control));
        Assert.Equal(0, settings.UnsavedCount);
    }

    [Fact]
    public void ASettingSetBackBesideARefusedChangeTakesTheStoredValue()
    {
        using var settings = new SettingsPage(SettingsServer.AllSettings, HttpStatusCode.NotFound);
        settings.Panel.Find("[data-editing-globalid-select]").Change("globalid");
        settings.Save();
        settings.Panel.Find("[data-editing-globalid-select]").Change("");
        settings.Panel.Find("[data-editing-update]").Change("true");
        settings.Server.SaveAnswer = """{ "success": false, "message": "The layer is locked." }""";
        settings.Server.AnswersReads();

        settings.Save();

        Assert.Equal("globalid", settings.Shown("[data-editing-globalid-select]"));
        Assert.Equal("true", settings.Shown("[data-editing-update]"));
        Assert.Equal(1, settings.UnsavedCount);
    }

    [Fact]
    public void TimeSwitchedOffBeforeItWasReadTakesTheStoredValue()
    {
        using var settings = new SettingsPage(SettingsServer.AllSettings, HttpStatusCode.NotFound);
        settings.Server.SaveAnswer = null;
        settings.Panel.Find("[data-settings-time-aware]").Change(true);
        settings.Save();
        settings.Panel.Find("[data-settings-time-aware]").Change(false);

        settings.Server.AnswersReads();
        settings.Save();

        Assert.Single(settings.Server.SentBodies);
        Assert.Equal("true", settings.Shown("[data-settings-time-aware]"));
    }

    [Fact]
    public void AStoredValueEmptiedAfterItWasReadIsCleared()
    {
        using var settings = new SettingsPage(SettingsServer.AllSettings, HttpStatusCode.NotFound);
        settings.Server.SaveAnswer = null;
        settings.Panel.Find("[data-settings-min-scale]").Change("75000");
        settings.Server.AnswersReads();
        settings.Save();

        settings.Panel.Find("[data-settings-min-scale]").Change("");
        settings.Server.SaveAnswer = SettingsServer.Confirmed;
        settings.Save();

        Assert.Equal("""{"display":{"clearMinScale":true}}""", settings.Server.SentBodies[^1]);
    }
}
