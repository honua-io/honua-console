using System.Net;
using System.Text;
using Bunit;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Tests;

public sealed class OperateSettingsCorsTests
{
    [Fact]
    public void OperateSettingsPage_EditsCorsOriginsWithoutReadFromColumn()
    {
        var corsOp = new StubCorsPolicyOperation();
        using var ctx = CreateSettingsContext(corsOp);
        var page = ctx.Render<OperateSettingsPage>();

        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("[data-server-info-table]")));

        var infoHeaders = page.FindAll("[data-server-info-table] th").Select(th => th.TextContent.Trim()).ToArray();
        Assert.Equal(["Category", "Setting", "Current value", "Scope"], infoHeaders);
        Assert.DoesNotContain("Read from", infoHeaders);

        AddAndSaveCorsOrigin(page, corsOp);

        page.Find("#settings-security-tab").Click();
        Assert.Equal(6, page.FindAll("[data-settings-security-shortcuts] a").Count);
    }

    [Fact]
    public void OperateSettingsPage_HasNoRuntimeSettingsControls()
    {
        using var ctx = CreateSettingsContext(new StubCorsPolicyOperation());
        var page = ctx.Render<OperateSettingsPage>();

        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("[data-server-info-table]")));
        Assert.Empty(page.FindAll("[data-settings-public-catalog],[data-settings-max-records],[data-settings-basemap-url],[data-settings-mapbox-token]"));
        Assert.DoesNotContain("Runtime GIS Settings", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void OperateSettingsPage_ShowsGracefulFallbackWhenOlderServerDoesNotSupportCors()
    {
        using var ctx = CreateSettingsContext(new UnsupportedConsoleCorsPolicyOperation());
        var page = ctx.Render<OperateSettingsPage>();

        page.Find("#settings-cors-tab").Click();
        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-cors-fallback]")));
    }

    [Fact]
    public async Task HonuaServerCorsPolicyOperation_RoundTripsCorsEndpoint()
    {
        using var http = new HttpClient(CreateCorsHandler()) { BaseAddress = new Uri("https://server.example.test") };
        using var op = new HonuaServerCorsPolicyOperation(http);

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
    public void OperateSettingsPage_CorsModalRefusesTheBareWildcard()
    {
        var corsOp = new StubCorsPolicyOperation();
        using var ctx = CreateSettingsContext(corsOp);
        var page = ctx.Render<OperateSettingsPage>();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("#settings-cors-tab")));
        page.Find("#settings-cors-tab").Click();
        page.Find("[data-cors-add-button]").Click();

        page.Find("[data-cors-modal-input]").Change("*");
        page.Find("[data-cors-modal-confirm]").Click();

        Assert.Contains("The server refuses *", page.Find("[data-cors-modal-error]").TextContent, StringComparison.Ordinal);
        Assert.Empty(page.FindAll("[data-cors-origin-row]"));
    }

    [Fact]
    public async Task HonuaServerCorsPolicyOperation_ReadsAZeroMinutePreflightCacheAsZero()
    {
        using var http = new HttpClient(new StubHttpHandler((_, _) =>
            JsonResponse("""{"success":true,"data":{"allowedOrigins":[],"allowCredentials":false,"preflightMaxAgeMinutes":0,"source":"database"}}""")))
        { BaseAddress = new Uri("https://server.example.test/") };
        using var op = new HonuaServerCorsPolicyOperation(http);

        var policy = await op.GetCorsPolicyAsync();

        Assert.Equal(0, policy.PreflightMaxAgeMinutes);
    }

    [Fact]
    public async Task HonuaServerCorsPolicyOperation_KeepsTheConfiguredApiPathPrefix()
    {
        var requested = new List<string>();
        using var http = new HttpClient(new StubHttpHandler((req, _) =>
        {
            requested.Add(req.RequestUri!.AbsolutePath);
            return JsonResponse("""{"success":true,"data":{"allowedOrigins":[],"allowCredentials":false,"preflightMaxAgeMinutes":5,"source":"database"}}""");
        }))
        { BaseAddress = new Uri("https://server.example.test/honua/") };
        using var op = new HonuaServerCorsPolicyOperation(http);

        await op.GetCorsPolicyAsync();

        Assert.Equal(["/honua/api/v1/admin/security/cors"], requested);
    }

    [Fact]
    public async Task HonuaServerCorsPolicyOperation_Handles404FallbackGracefully()
    {
        using var notFoundHttp = new HttpClient(new StubHttpHandler((_, _) => new HttpResponseMessage(HttpStatusCode.NotFound)))
        {
            BaseAddress = new Uri("https://older.example.test")
        };
        using var olderOp = new HonuaServerCorsPolicyOperation(notFoundHttp);

        var unsupportedCors = await olderOp.GetCorsPolicyAsync();
        Assert.False(unsupportedCors.Bound);
        Assert.False(unsupportedCors.Supported);
    }

    private static void AddAndSaveCorsOrigin(
        IRenderedComponent<OperateSettingsPage> page,
        StubCorsPolicyOperation corsOp)
    {
        page.Find("#settings-cors-tab").Click();
        Assert.Contains("No origins allowed: all cross-origin browser requests are refused.", page.Find("[data-cors-no-origins]").TextContent, StringComparison.Ordinal);
        Assert.DoesNotContain("Allow all origins", page.Markup, StringComparison.Ordinal);
        page.Find("[data-cors-add-button]").Click();
        Assert.NotNull(page.Find("[data-cors-modal]"));
        page.Find("[data-cors-modal-input]").Change("https://gis.maui.gov/");
        page.Find("[data-cors-modal-confirm]").Click();

        Assert.Single(page.FindAll("[data-cors-origin-row]"));
        page.Find("[data-cors-save]").Click();

        page.WaitForAssertion(() => Assert.NotNull(corsOp.LastCorsUpdate));
        Assert.Equal(["https://gis.maui.gov"], corsOp.LastCorsUpdate!.AllowedOrigins);
        Assert.Contains("Saved", page.Find("[data-cors-result]").TextContent, StringComparison.Ordinal);
    }

    private static StubHttpHandler CreateCorsHandler() => new((req, _) =>
        (req.Method.Method, req.RequestUri!.AbsolutePath) switch
        {
            ("GET", "/api/v1/admin/security/cors") => JsonResponse("""{"success":true,"data":{"allowedOrigins":["https://app.example.com"],"allowCredentials":true,"preflightMaxAgeMinutes":15,"source":"database"}}"""),
            ("PUT", "/api/v1/admin/security/cors") => JsonResponse("""{"success":true,"data":{"allowedOrigins":["https://maps.example.com"],"allowCredentials":false,"preflightMaxAgeMinutes":10,"source":"database"}}"""),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound)
        });

    private static BunitContext CreateSettingsContext(IConsoleCorsPolicyOperation corsOp)
    {
        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        ctx.Services.AddSingleton<IOperateTransitionDataSource>(new ConsoleOverhaulShellAndSettingsTests.OverhaulTransitionDataSource());
        ctx.Services.AddSingleton<IConsoleCorsPolicyOperation>(corsOp);
        return ctx;
    }

    private static HttpResponseMessage JsonResponse(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json")
    };

    private sealed class StubCorsPolicyOperation : IConsoleCorsPolicyOperation
    {
        public ConsoleCorsPolicyUpdate? LastCorsUpdate { get; private set; }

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
