using Bunit;
using Bunit.TestDoubles;
using Honua.Console.Contracts;
using Honua.Console.Shell.Components.Operate;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Tests;

public sealed class PublishAndExportOverhaulTests
{
    [Fact]
    public void AddDataHub_RendersThreeCleanCardsWithoutDeadStyleStep()
    {
        using var ctx = new BunitContext();
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        ctx.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        ctx.Services.AddSingleton<IConsoleFileImportOperation>(new UnsupportedConsoleFileImportOperation());
        ctx.Services.AddSingleton<IOperateTransitionDataSource>(new OverhaulOperateDataSource());

        var cut = ctx.Render<DataToPublishFlow>();

        Assert.NotNull(cut.Find("[data-add-data-card='table']"));
        Assert.NotNull(cut.Find("[data-add-data-card='file']"));
        Assert.NotNull(cut.Find("[data-add-data-card='remote']"));
        Assert.DoesNotContain("Go live does not apply the style", cut.Markup, StringComparison.Ordinal);
        Assert.Empty(cut.FindAll("[data-step-rail]"));
    }

    [Fact]
    public void PublishLayerPage_ProvidesExistingServiceDropdownRemovesSaveDraftAndPreselectsConnectionTable()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        var connectionId = "44444444-0000-4000-8000-000000000004";
        var operateData = OverhaulOperateDataSource.WithConnection(connectionId);
        operateData.Services = [new OperateServiceDetail("maui_gis", "Maui GIS", "FeatureServer", "Running", "Honua", [], [], [])];
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        ctx.Services.AddSingleton<IConsoleNotificationService, ConsoleNotificationService>();
        ctx.Services.AddSingleton<IOperateTransitionDataSource>(operateData);
        ctx.Services.AddSingleton<IServiceLayerPublishOperation>(OverhaulPublishOperation.WithTable("roads", "LineString"));
        ctx.Services.GetRequiredService<BunitNavigationManager>()
            .NavigateTo($"operate/publishing/quick?connectionId={connectionId}&schema=public&table=roads");

        var page = ctx.Render<OperatePublishLayerPage>();

        Assert.Empty(page.FindAll("[data-workspace-save]"));
        Assert.DoesNotContain("The logical Service identity stays the same", page.Markup, StringComparison.Ordinal);
        var serviceSelect = page.Find("[data-publish-service-select]");
        Assert.Contains("Create new service", serviceSelect.InnerHtml, StringComparison.Ordinal);
        Assert.Contains("Maui GIS", serviceSelect.InnerHtml, StringComparison.Ordinal);
        Assert.Equal(connectionId, page.Find("[data-workspace-field='connectionId']").GetAttribute("value"));
        Assert.Equal("public.roads", page.Find("[data-workspace-field='table']").GetAttribute("value"));
    }

    [Fact]
    public void ExportNewPage_DirectVisitWithCatalog_ExportsTheChosenLayerByItsServiceLayerIndex()
    {
        using var ctx = new BunitContext();
        var exportsClient = new StubExportsClient
        {
            Create = OperateSectionResult<ExportResponse>.Allowed(new ExportResponse { Id = "maui-parcels", Status = "running" }, message: "Export started.")
        };
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        ctx.Services.AddSingleton<IConsoleExportsClient>(exportsClient);
        ctx.Services.AddSingleton<IOperateTransitionDataSource>(new OverhaulOperateDataSource { Services = [MauiGisWithParcelsAndRoads()] });
        ctx.Services.GetRequiredService<BunitNavigationManager>().NavigateTo("operate/exports/new");

        var page = ctx.Render<OperateExportNewPage>();

        Assert.NotNull(page.Find("[data-export-service-select]"));
        page.Find("[data-export-layer-select]").Change("1");
        page.Find("[data-export-create]").Click();

        var request = Assert.Single(exportsClient.CreateCalls);
        Assert.Equal("maui_gis", request.Source.ServiceId);
        Assert.Equal(1, request.Source.LayerId);
        Assert.Equal("Roads", request.Source.Name);
        Assert.NotNull(page.Find("[data-export-started]"));
    }

    [Fact]
    public void ExportNewPage_DirectVisit_OffersOnlyLayersWithAKnownServiceLayerIndex()
    {
        using var ctx = new BunitContext();
        var unindexed = new OperateServiceLayer(7, "Legacy", "Point", "res-7", "legacy");
        var service = MauiGisWithParcelsAndRoads();
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        ctx.Services.AddSingleton<IConsoleExportsClient>(new StubExportsClient());
        ctx.Services.AddSingleton<IOperateTransitionDataSource>(new OverhaulOperateDataSource
        {
            Services = [service with { Layers = [.. service.Layers, unindexed] }]
        });
        ctx.Services.GetRequiredService<BunitNavigationManager>().NavigateTo("operate/exports/new");

        var page = ctx.Render<OperateExportNewPage>();

        var offered = page.FindAll("[data-export-layer-select] option").Select(option => option.GetAttribute("value")).ToArray();
        Assert.Equal(["", "0", "1"], offered);
    }

    private static OperateServiceDetail MauiGisWithParcelsAndRoads() => new(
        "maui_gis",
        "Maui GIS",
        "FeatureServer",
        "Running",
        "Honua",
        [
            new OperateServiceLayer(5, "Parcels", "MultiPolygon", "res-5", "parcels") { ServiceLayerIndex = new ServiceLayerIndex(0) },
            new OperateServiceLayer(6, "Roads", "LineString", "res-6", "roads") { ServiceLayerIndex = new ServiceLayerIndex(1) }
        ],
        [],
        []);
}
