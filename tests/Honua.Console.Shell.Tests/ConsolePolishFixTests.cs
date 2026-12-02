using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Honua.Console.Shell.Tests;

public sealed class ConsolePolishFixTests
{
    [Fact]
    public void TimestampFormatterConvertsToSpecifiedLocalTimeZone()
    {
        var utcMoment = new DateTimeOffset(2026, 12, 2, 4, 30, 15, TimeSpan.Zero);
        var hawaii = TimeZoneInfo.CreateCustomTimeZone("Pacific/Honolulu", TimeSpan.FromHours(-10), "Hawaii Standard Time", "HST");

        Assert.Equal("2026-12-01 18:30 HST", ConsoleTimestampFormatter.FormatDateTime(utcMoment, hawaii));
        Assert.Equal("2026-12-01 18:30:15 HST", ConsoleTimestampFormatter.FormatDateTimeWithSeconds(utcMoment, hawaii));
        Assert.Equal("18:30:15 HST", ConsoleTimestampFormatter.FormatTime(utcMoment, hawaii));
        Assert.Equal("2026-12-02 04:30:15 UTC", ConsoleTimestampFormatter.FormatDateTimeWithSeconds(utcMoment, TimeZoneInfo.Utc));
    }

    [Theory]
    [InlineData("VectorTileServer", "Maui_Parcels", "Planning", "/rest/services/Planning/Maui_Parcels/VectorTileServer")]
    [InlineData("OGC-API-Tiles", "Maui_Parcels", "Planning", "/ogc/tiles")]
    [InlineData("OGC-API-Maps", "Maui_Parcels", "Planning", "/ogc/maps")]
    [InlineData("OGC-API-Coverages", "Maui_Parcels", "Planning", "/ogc/coverages")]
    [InlineData("SensorThings", "Maui_Parcels", "Planning", "/sta/v1.1")]
    [InlineData("OgcApiTiles", "Maui_Parcels", "Planning", "/ogc/tiles")]
    public void ServedRoutesResolveServerProtocolNames(string protocol, string service, string folder, string expectedPath)
    {
        Assert.Equal(expectedPath, HonuaServedRoutes.PathFor(service, protocol, folder));
    }

    [Theory]
    [InlineData("FeatureServer", "https://localhost:8787/rest/services/PublicWorks/Maui_Transportation/FeatureServer", "https://localhost:8787/rest/services/PublicWorks/Maui_Transportation/FeatureServer?f=pjson")]
    [InlineData("MapServer", "https://localhost:8787/rest/services/Planning/Maui_Parcels/MapServer", "https://localhost:8787/rest/services/Planning/Maui_Parcels/MapServer?f=pjson")]
    [InlineData("VectorTileServer", "https://localhost:8787/rest/services/Planning/Maui_Parcels/VectorTileServer", "https://localhost:8787/rest/services/Planning/Maui_Parcels/VectorTileServer?f=pjson")]
    [InlineData("FeatureServer", "https://localhost:8787/rest/services/a/FeatureServer?f=json", "https://localhost:8787/rest/services/a/FeatureServer?f=json")]
    [InlineData("OgcFeatures", "https://localhost:8787/ogc/features", "https://localhost:8787/ogc/features")]
    public void BrowserHrefForAppendsPjsonToGeoServicesLinks(string protocol, string input, string expected)
    {
        Assert.Equal(expected, HonuaServedRoutes.BrowserHrefFor(protocol, input));
    }

    [Fact]
    public async Task OperateHealthRendersNotDeclaredInsteadOfSkewedWhenNoPlatformReleaseDeclared()
    {
        const string json = """
            {
              "overallStatus": "Healthy",
              "deploy": {
                "readyForCoordinatedDeploy": true,
                "pendingMigrationsCount": 0,
                "pendingContractScriptsCount": 0,
                "platformRelease": {
                  "releaseDeclared": false,
                  "isCoVersioned": false,
                  "skewedIds": []
                }
              }
            }
            """;
        var snapshot = System.Text.Json.JsonSerializer.Deserialize<OpsHealthSnapshotResponse>(json)!;
        var view = OpsHealthDataSource.Map(snapshot);

        var services = new ServiceCollection();
        services.AddSingleton<IOpsHealthDataSource>(new StubHealthSource(view));
        services.AddSingleton<NavigationManager>(new FakeNavigationManager());
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, NullLoggerFactory.Instance);

        var html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var output = await renderer.RenderComponentAsync<OperateHealthPage>();
            return output.ToHtmlString();
        });

        Assert.Contains("not declared", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(">skewed<", html, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class StubHealthSource(OpsHealthView view) : IOpsHealthDataSource
    {
        public Task<OperateSectionResult<OpsHealthView>> GetSnapshotAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(OperateSectionResult<OpsHealthView>.Allowed(view));

        public Task<OperateSectionResult<OpsHealthTrendView>> GetHistoryAsync(
            OpsHealthTrendRangeSelection selection, CancellationToken cancellationToken = default) =>
            Task.FromResult(OperateSectionResult<OpsHealthTrendView>.Denied(OperateSectionStatus.Unsupported, "n/a"));
    }

    private sealed class FakeNavigationManager : NavigationManager
    {
        public FakeNavigationManager() => Initialize("http://localhost/console/", "http://localhost/console/operate/health");
        protected override void NavigateToCore(string uri, bool forceLoad) { }
    }
}
