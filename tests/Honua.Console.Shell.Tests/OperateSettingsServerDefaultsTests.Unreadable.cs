using Bunit;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;

namespace Honua.Console.Shell.Tests;

public sealed partial class OperateSettingsServerDefaultsTests
{
    [Fact]
    public void ServerDefaultsTab_ReplacingUnreadableSettingsStatesTheCatalogChoice()
    {
        var settingsOp = new StubServerSettingsOperation(BoundSettingsWithoutToken() with { Source = "unreadable", PublicCatalogEnabled = false });
        using var ctx = CreateSettingsContext(settingsOp);
        var page = ctx.Render<OperateSettingsPage>();
        page.Find("#settings-defaults-tab").Click();
        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-settings-defaults-unreadable]")));

        page.Find("[data-settings-defaults-save]").Click();

        page.WaitForAssertion(() => Assert.Equal(false, settingsOp.LastUpdate?.PublicCatalogEnabled));
    }

    [Fact]
    public void ServerDefaultsTab_NewRecordCountOverUnreadableSettingsSendsEveryDefault()
    {
        var settingsOp = new StubServerSettingsOperation(BoundSettingsWithoutToken() with { Source = "unreadable", PublicCatalogEnabled = false });
        using var ctx = CreateSettingsContext(settingsOp);
        var page = ctx.Render<OperateSettingsPage>();
        page.Find("#settings-defaults-tab").Click();
        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-settings-max-records]")));

        page.Find("[data-settings-max-records]").Input("500");
        page.Find("[data-settings-defaults-save]").Click();

        page.WaitForAssertion(() => Assert.Equal(
            new ConsoleServerSettingsUpdate { PublicCatalogEnabled = false, DefaultMaxRecordCount = 500 }, settingsOp.LastUpdate));
    }

    [Fact]
    public void ServerDefaultsTab_SettingsThatBecameUnreadableAreReplacedOnlyByASecondSave()
    {
        var settingsOp = new StubServerSettingsOperation(BoundSettingsWithoutToken());
        using var ctx = CreateSettingsContext(settingsOp);
        var page = ctx.Render<OperateSettingsPage>();
        page.Find("#settings-defaults-tab").Click();
        page.Find("[data-settings-max-records]").Input("500");
        settingsOp.Current = settingsOp.Current with { Source = "unreadable", PublicCatalogEnabled = false };

        page.Find("[data-settings-defaults-save]").Click();
        Assert.Null(settingsOp.LastUpdate);
        Assert.Contains("can no longer be read", page.Find("[data-settings-defaults-result]").TextContent, StringComparison.Ordinal);
        page.Find("[data-settings-defaults-save]").Click();

        Assert.Equal(new ConsoleServerSettingsUpdate { PublicCatalogEnabled = true, DefaultMaxRecordCount = 500 }, settingsOp.LastUpdate);
    }

    [Theory]
    [InlineData("readable again", "can be read again", "2000")]
    [InlineData("no answer", "could not be read", "500")]
    public void ServerDefaultsTab_NothingIsSavedWhenTheStoredSettingsAreNotAsShown(string now, string explanation, string shown)
    {
        var stored = BoundSettingsWithoutToken();
        var settingsOp = new StubServerSettingsOperation(stored with { Source = "unreadable", PublicCatalogEnabled = false });
        using var ctx = CreateSettingsContext(settingsOp);
        var page = ctx.Render<OperateSettingsPage>();
        page.Find("#settings-defaults-tab").Click();
        page.Find("[data-settings-max-records]").Input("500");
        settingsOp.Current = now == "no answer" ? ConsoleServerSettings.Unavailable("No answer.") : stored;

        page.Find("[data-settings-defaults-save]").Click();

        Assert.Null(settingsOp.LastUpdate);
        Assert.Contains(explanation, page.Find("[data-settings-defaults-result]").TextContent, StringComparison.Ordinal);
        Assert.Equal(shown, page.Find("[data-settings-max-records]").GetAttribute("value"));
    }
}
