using System.Net;
using System.Text;
using Bunit;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Tests;

public sealed class OperateSettingsRuntimeAndCorsTests
{
    [Fact]
    public void OperateSettingsPage_EditsRuntimeSettingsAndCorsOriginsWithoutReadFromColumn()
    {
        var runtimeOp = new StubRuntimeSettingsOperation();
        using var ctx = CreateSettingsContext(runtimeOp);
        var page = ctx.Render<OperateSettingsPage>();

        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-runtime-settings-form]")));

        var infoHeaders = page.FindAll("[data-server-info-table] th").Select(th => th.TextContent.Trim()).ToArray();
        Assert.Equal(["Category", "Setting", "Current value", "Scope"], infoHeaders);
        Assert.DoesNotContain("Read from", infoHeaders);

        EditAndSaveRuntimeSettings(page, runtimeOp);
        AddAndSaveCorsOrigin(page, runtimeOp);

        page.Find("#settings-security-tab").Click();
        Assert.Equal(6, page.FindAll("[data-settings-security-shortcuts] a").Count);
    }

    [Fact]
    public void OperateSettingsPage_ShowsGracefulFallbackWhenOlderServerDoesNotSupportRuntimeEndpoints()
    {
        using var ctx = CreateSettingsContext(new UnsupportedConsoleServerRuntimeSettingsOperation());
        var page = ctx.Render<OperateSettingsPage>();

        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-runtime-settings-fallback]")));
        page.Find("#settings-cors-tab").Click();
        Assert.NotNull(page.Find("[data-cors-fallback]"));
    }

    [Fact]
    public async Task HonuaServerRuntimeSettingsOperation_RoundTripsRuntimeAndCorsEndpoints()
    {
        using var http = new HttpClient(CreateRuntimeAndCorsHandler()) { BaseAddress = new Uri("https://server.example.test") };
        using var op = new HonuaServerRuntimeSettingsOperation(http);

        var runtime = await op.GetRuntimeSettingsAsync();
        Assert.True(runtime.Bound);
        Assert.Equal(2000, runtime.DefaultMaxRecordCount);
        Assert.True(runtime.HasMapboxToken);

        var savedRuntime = await op.SaveRuntimeSettingsAsync(new ConsoleServerRuntimeSettingsUpdate
        {
            PublicCatalogEnabled = false,
            DefaultMaxRecordCount = 5000,
            ClearMapboxToken = true
        });
        Assert.True(savedRuntime.Succeeded);
        Assert.False(savedRuntime.Settings!.PublicCatalogEnabled);

        var cors = await op.GetCorsPolicyAsync();
        Assert.True(cors.Bound);
        Assert.Equal(["https://app.example.com"], cors.AllowedOrigins);
        Assert.True(cors.AllowCredentials);

        var savedCors = await op.SaveCorsPolicyAsync(new ConsoleCorsPolicyUpdate
        {
            AllowedOrigins = ["https://maps.example.com"],
            AllowCredentials = false,
            PreflightMaxAgeMinutes = 10
        });
        Assert.True(savedCors.Succeeded);
        Assert.Equal(["https://maps.example.com"], savedCors.Policy!.AllowedOrigins);
    }

    [Fact]
    public async Task HonuaServerRuntimeSettingsOperation_KeepsTheConfiguredApiPathPrefix()
    {
        var requested = new List<string>();
        using var http = new HttpClient(new StubHttpHandler((req, _) =>
        {
            requested.Add(req.RequestUri!.AbsolutePath);
            return JsonResponse("""{"success":true,"data":{"allowedOrigins":[],"allowCredentials":false,"preflightMaxAgeMinutes":5,"source":"database"}}""");
        }))
        { BaseAddress = new Uri("https://server.example.test/honua/") };
        using var op = new HonuaServerRuntimeSettingsOperation(http);

        await op.GetCorsPolicyAsync();

        Assert.Equal(["/honua/api/v1/admin/security/cors"], requested);
    }

    [Fact]
    public async Task HonuaServerRuntimeSettingsOperation_Handles404FallbackGracefully()
    {
        using var notFoundHttp = new HttpClient(new StubHttpHandler((_, _) => new HttpResponseMessage(HttpStatusCode.NotFound)))
        {
            BaseAddress = new Uri("https://older.example.test")
        };
        using var olderOp = new HonuaServerRuntimeSettingsOperation(notFoundHttp);

        var unsupportedRuntime = await olderOp.GetRuntimeSettingsAsync();
        Assert.False(unsupportedRuntime.Bound);
        Assert.False(unsupportedRuntime.Supported);

        var unsupportedCors = await olderOp.GetCorsPolicyAsync();
        Assert.False(unsupportedCors.Bound);
        Assert.False(unsupportedCors.Supported);
    }

    private static void EditAndSaveRuntimeSettings(
        IRenderedComponent<OperateSettingsPage> page,
        StubRuntimeSettingsOperation runtimeOp)
    {
        page.Find("[data-settings-public-catalog]").Change(false);
        Assert.NotNull(page.Find("[data-settings-catalog-warning]"));
        page.Find("[data-settings-max-records]").Change("2500");
        page.Find("[data-settings-basemap-url]").Change("https://basemaps.example.test/style.json");
        page.Find("[data-settings-runtime-save]").Click();

        page.WaitForAssertion(() => Assert.NotNull(runtimeOp.LastRuntimeUpdate));
        Assert.False(runtimeOp.LastRuntimeUpdate!.PublicCatalogEnabled);
        Assert.Equal(2500, runtimeOp.LastRuntimeUpdate.DefaultMaxRecordCount);
        Assert.Equal("https://basemaps.example.test/style.json", runtimeOp.LastRuntimeUpdate.DefaultBasemapUrl);
        Assert.Contains("Saved", page.Find("[data-settings-runtime-result]").TextContent, StringComparison.Ordinal);
    }

    private static void AddAndSaveCorsOrigin(
        IRenderedComponent<OperateSettingsPage> page,
        StubRuntimeSettingsOperation runtimeOp)
    {
        page.Find("#settings-cors-tab").Click();
        Assert.NotNull(page.Find("[data-cors-allow-all]"));
        page.Find("[data-cors-add-button]").Click();
        Assert.NotNull(page.Find("[data-cors-modal]"));
        page.Find("[data-cors-modal-input]").Change("https://gis.maui.gov/");
        page.Find("[data-cors-modal-confirm]").Click();

        Assert.Single(page.FindAll("[data-cors-origin-row]"));
        page.Find("[data-cors-save]").Click();

        page.WaitForAssertion(() => Assert.NotNull(runtimeOp.LastCorsUpdate));
        Assert.Equal(["https://gis.maui.gov"], runtimeOp.LastCorsUpdate!.AllowedOrigins);
        Assert.Contains("Saved", page.Find("[data-cors-result]").TextContent, StringComparison.Ordinal);
    }

    private static StubHttpHandler CreateRuntimeAndCorsHandler() => new((req, _) =>
        (req.Method.Method, req.RequestUri!.AbsolutePath) switch
        {
            ("GET", "/api/v1/admin/settings/runtime") => JsonResponse("""{"success":true,"data":{"publicCatalogEnabled":true,"defaultMaxRecordCount":2000,"defaultBasemapUrl":"https://tiles.example/style.json","hasMapboxToken":true,"source":"database"}}"""),
            ("PUT", "/api/v1/admin/settings/runtime") => JsonResponse("""{"success":true,"data":{"publicCatalogEnabled":false,"defaultMaxRecordCount":5000,"defaultBasemapUrl":"","hasMapboxToken":false,"source":"database"}}"""),
            ("GET", "/api/v1/admin/security/cors") => JsonResponse("""{"success":true,"data":{"allowedOrigins":["https://app.example.com"],"allowCredentials":true,"preflightMaxAgeMinutes":15,"source":"database"}}"""),
            ("PUT", "/api/v1/admin/security/cors") => JsonResponse("""{"success":true,"data":{"allowedOrigins":["https://maps.example.com"],"allowCredentials":false,"preflightMaxAgeMinutes":10,"source":"database"}}"""),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound)
        });

    private static BunitContext CreateSettingsContext(IConsoleServerRuntimeSettingsOperation runtimeOp)
    {
        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        ctx.Services.AddSingleton<IOperateTransitionDataSource>(new ConsoleOverhaulShellAndSettingsTests.OverhaulTransitionDataSource());
        ctx.Services.AddSingleton<IConsoleServerRuntimeSettingsOperation>(runtimeOp);
        return ctx;
    }

    private static HttpResponseMessage JsonResponse(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json")
    };

    private sealed class StubRuntimeSettingsOperation : IConsoleServerRuntimeSettingsOperation
    {
        public ConsoleServerRuntimeSettingsUpdate? LastRuntimeUpdate { get; private set; }
        public ConsoleCorsPolicyUpdate? LastCorsUpdate { get; private set; }

        public Task<ConsoleServerRuntimeSettings> GetRuntimeSettingsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new ConsoleServerRuntimeSettings
            {
                Bound = true,
                Supported = true,
                PublicCatalogEnabled = true,
                DefaultMaxRecordCount = 1000,
                DefaultBasemapUrl = "https://demotiles.maplibre.org/style.json",
                HasMapboxToken = false,
                Source = "configuration"
            });

        public Task<ConsoleServerRuntimeSettingsSaveResult> SaveRuntimeSettingsAsync(ConsoleServerRuntimeSettingsUpdate update, CancellationToken cancellationToken = default)
        {
            LastRuntimeUpdate = update;
            return Task.FromResult(new ConsoleServerRuntimeSettingsSaveResult
            {
                Succeeded = true,
                State = "Saved",
                Detail = "Saved runtime settings.",
                Settings = new ConsoleServerRuntimeSettings
                {
                    Bound = true,
                    Supported = true,
                    PublicCatalogEnabled = update.PublicCatalogEnabled ?? true,
                    DefaultMaxRecordCount = update.DefaultMaxRecordCount ?? 1000,
                    DefaultBasemapUrl = update.DefaultBasemapUrl,
                    HasMapboxToken = !update.ClearMapboxToken && !string.IsNullOrWhiteSpace(update.MapboxToken),
                    Source = "database"
                }
            });
        }

        public Task<ConsoleCorsPolicy> GetCorsPolicyAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new ConsoleCorsPolicy
            {
                Bound = true,
                Supported = true,
                AllowedOrigins = [],
                AllowCredentials = false,
                PreflightMaxAgeMinutes = 10,
                Source = "configuration"
            });

        public Task<ConsoleCorsPolicySaveResult> SaveCorsPolicyAsync(ConsoleCorsPolicyUpdate update, CancellationToken cancellationToken = default)
        {
            LastCorsUpdate = update;
            return Task.FromResult(new ConsoleCorsPolicySaveResult
            {
                Succeeded = true,
                State = "Saved",
                Detail = "Saved CORS origins.",
                Policy = new ConsoleCorsPolicy
                {
                    Bound = true,
                    Supported = true,
                    AllowedOrigins = update.AllowedOrigins,
                    AllowCredentials = update.AllowCredentials ?? false,
                    PreflightMaxAgeMinutes = update.PreflightMaxAgeMinutes ?? 10,
                    Source = "database"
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
