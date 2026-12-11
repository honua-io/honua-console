using System.Net;
using System.Text;
using Bunit;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Tests;

public sealed class OperateSettingsServerDefaultsTests
{
    private const string SettingsJson =
        """{"success":true,"data":{"publicCatalogEnabled":true,"defaultMaxRecordCount":2000,"maxRecordCountLimit":10000,"defaultBasemapUrl":"https://tiles.example.com/{z}/{x}/{y}.png?key={token}","basemapTokenConfigured":true,"source":"runtime"}}""";

    [Fact]
    public void ServerDefaultsTab_SavesTheDraftAndNeverShowsTheToken()
    {
        var settingsOp = new StubServerSettingsOperation(BoundSettings(tokenConfigured: true));
        using var ctx = CreateSettingsContext(settingsOp);
        var page = ctx.Render<OperateSettingsPage>();

        page.Find("#settings-defaults-tab").Click();
        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-settings-public-catalog]")));
        Assert.Contains("Set.", page.Find("[data-settings-basemap-token-status]").TextContent, StringComparison.Ordinal);
        Assert.Equal(string.Empty, page.Find("[data-settings-basemap-token]").GetAttribute("value") ?? string.Empty);

        page.Find("[data-settings-public-catalog]").Change(false);
        page.Find("[data-settings-max-records]").Change("500");
        page.Find("[data-settings-basemap-token]").Change("new-provider-token");
        page.Find("[data-settings-defaults-save]").Click();

        page.WaitForAssertion(() => Assert.NotNull(settingsOp.LastUpdate));
        Assert.False(settingsOp.LastUpdate!.PublicCatalogEnabled);
        Assert.Equal(500, settingsOp.LastUpdate.DefaultMaxRecordCount);
        Assert.Equal("new-provider-token", settingsOp.LastUpdate.BasemapToken);
        Assert.Contains("Saved", page.Find("[data-settings-defaults-result]").TextContent, StringComparison.Ordinal);
        Assert.DoesNotContain("new-provider-token", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void ServerDefaultsTab_RemovingTheTokenSendsAnEmptyToken()
    {
        var settingsOp = new StubServerSettingsOperation(BoundSettings(tokenConfigured: true));
        using var ctx = CreateSettingsContext(settingsOp);
        var page = ctx.Render<OperateSettingsPage>();

        page.Find("#settings-defaults-tab").Click();
        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-settings-basemap-token-remove]")));
        page.Find("[data-settings-basemap-token-remove]").Change(true);
        page.Find("[data-settings-defaults-save]").Click();

        page.WaitForAssertion(() => Assert.NotNull(settingsOp.LastUpdate));
        Assert.Equal(string.Empty, settingsOp.LastUpdate!.BasemapToken);
    }

    [Fact]
    public void ServerDefaultsTab_ShowsTheServerValidationMessage()
    {
        var settingsOp = new StubServerSettingsOperation(BoundSettings(tokenConfigured: false))
        {
            SaveResult = new ConsoleServerSettingsSaveResult
            {
                Succeeded = false,
                State = "Rejected",
                Detail = "defaultBasemapUrl must be an absolute HTTPS URL."
            }
        };
        using var ctx = CreateSettingsContext(settingsOp);
        var page = ctx.Render<OperateSettingsPage>();

        page.Find("#settings-defaults-tab").Click();
        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-settings-basemap-url]")));
        Assert.Contains("Not set.", page.Find("[data-settings-basemap-token-status]").TextContent, StringComparison.Ordinal);
        page.Find("[data-settings-basemap-url]").Change("http://tiles.example.com");
        page.Find("[data-settings-defaults-save]").Click();

        page.WaitForAssertion(() => Assert.Contains(
            "absolute HTTPS URL",
            page.Find("[data-settings-defaults-result]").TextContent,
            StringComparison.Ordinal));
        Assert.Equal("alert", page.Find("[data-settings-defaults-result]").GetAttribute("role"));
    }

    [Fact]
    public void ServerDefaultsTab_ShowsTheFallbackWithoutALiveServer()
    {
        using var ctx = CreateSettingsContext(new UnsupportedConsoleServerSettingsOperation());
        var page = ctx.Render<OperateSettingsPage>();

        page.Find("#settings-defaults-tab").Click();

        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-settings-defaults-fallback]")));
        Assert.Empty(page.FindAll("[data-settings-defaults-save]"));
    }

    [Fact]
    public async Task HonuaServerSettingsOperation_RoundTripsTheSettingsEndpoint()
    {
        string? putBody = null;
        using var http = new HttpClient(new StubHttpHandler((request, body) =>
        {
            if (request.Method == HttpMethod.Put)
            {
                putBody = body;
            }

            return request.RequestUri!.AbsolutePath == "/api/v1/admin/server/settings"
                ? JsonResponse(SettingsJson)
                : new HttpResponseMessage(HttpStatusCode.NotFound);
        }))
        { BaseAddress = new Uri("https://server.example.test") };
        using var op = new HonuaServerSettingsOperation(http);

        var settings = await op.GetServerSettingsAsync();
        var saved = await op.SaveServerSettingsAsync(new ConsoleServerSettingsUpdate { PublicCatalogEnabled = false });

        Assert.True(settings.Bound);
        Assert.Equal(2000, settings.DefaultMaxRecordCount);
        Assert.True(settings.BasemapTokenConfigured);
        Assert.True(saved.Succeeded);
        Assert.Equal("""{"publicCatalogEnabled":false}""", putBody);
    }

    [Fact]
    public async Task HonuaServerSettingsOperation_OlderServerIsUnsupported()
    {
        using var http = new HttpClient(new StubHttpHandler((_, _) => new HttpResponseMessage(HttpStatusCode.NotFound)))
        {
            BaseAddress = new Uri("https://older.example.test")
        };
        using var op = new HonuaServerSettingsOperation(http);

        var settings = await op.GetServerSettingsAsync();
        var saved = await op.SaveServerSettingsAsync(new ConsoleServerSettingsUpdate());

        Assert.False(settings.Bound);
        Assert.False(settings.Supported);
        Assert.True(saved.Unsupported);
    }

    private static ConsoleServerSettings BoundSettings(bool tokenConfigured) => new()
    {
        Bound = true,
        Supported = true,
        PublicCatalogEnabled = true,
        DefaultMaxRecordCount = 2000,
        MaxRecordCountLimit = 10000,
        BasemapTokenConfigured = tokenConfigured,
        Source = "configuration"
    };

    private static BunitContext CreateSettingsContext(IConsoleServerSettingsOperation settingsOp)
    {
        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        ctx.Services.AddSingleton<IOperateTransitionDataSource>(new ConsoleOverhaulShellAndSettingsTests.OverhaulTransitionDataSource());
        ctx.Services.AddSingleton<IConsoleCorsPolicyOperation>(new UnsupportedConsoleCorsPolicyOperation());
        ctx.Services.AddSingleton<IConsoleServerSettingsOperation>(settingsOp);
        return ctx;
    }

    private static HttpResponseMessage JsonResponse(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json")
    };

    private sealed class StubServerSettingsOperation(ConsoleServerSettings settings) : IConsoleServerSettingsOperation
    {
        public ConsoleServerSettingsUpdate? LastUpdate { get; private set; }

        public ConsoleServerSettingsSaveResult? SaveResult { get; init; }

        public Task<ConsoleServerSettings> GetServerSettingsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(settings);

        public Task<ConsoleServerSettingsSaveResult> SaveServerSettingsAsync(
            ConsoleServerSettingsUpdate update,
            CancellationToken cancellationToken = default)
        {
            LastUpdate = update;
            return Task.FromResult(SaveResult ?? new ConsoleServerSettingsSaveResult
            {
                Succeeded = true,
                State = "Saved",
                Detail = "Saved server defaults.",
                Settings = settings with
                {
                    PublicCatalogEnabled = update.PublicCatalogEnabled ?? settings.PublicCatalogEnabled,
                    DefaultMaxRecordCount = update.DefaultMaxRecordCount ?? settings.DefaultMaxRecordCount,
                    BasemapTokenConfigured = update.BasemapToken is null ? settings.BasemapTokenConfigured : update.BasemapToken.Length > 0
                }
            });
        }
    }

    private sealed class StubHttpHandler(Func<HttpRequestMessage, string?, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            return responder(request, body);
        }
    }
}
