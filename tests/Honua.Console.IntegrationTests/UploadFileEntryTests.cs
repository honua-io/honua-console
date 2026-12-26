using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell;
using Honua.Console.Shell.Components.Operate;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed class UploadFileEntryTests
{
    [Theory]
    [InlineData(false, "/operate/resources/import?from=add-data")]
    [InlineData(true, "/operate/resources/import/task")]
    public void UploadFileUsesTheImplementedImportUnlessWorkspaceIsEnabled(bool experimental, string expected)
    {
        using var context = CreateContext(experimental);
        context.Services.AddSingleton<IConsoleFileImportOperation>(new UnsupportedConsoleFileImportOperation());
        context.Services.AddSingleton<IOperateTransitionDataSource>(new UnsupportedOperateTransitionDataSource());
        context.Services.AddSingleton<IServiceConfigurationOperation>(new UnsupportedServiceConfigurationOperation());
        context.Services.AddSingleton<IStudioMapStyleCatalogDataSource>(new UnsupportedStudioMapStyleCatalogDataSource());
        var page = context.Render<DataToPublishFlow>(parameters => parameters.Add(flow => flow.InitialSource, "file"));
        page.WaitForAssertion(() => Assert.Equal(expected, page.Find("a.console-button").GetAttribute("href")));
        var tabs = page.FindAll("[data-add-data-intake] [role='tab']");
        Assert.Equal("true", page.Find("[data-add-data-intake] [data-intake-mode='File']").GetAttribute("aria-selected"));
        Assert.All(tabs.Where(t => t.GetAttribute("data-intake-mode") != "File"), t => Assert.Equal("false", t.GetAttribute("aria-selected")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TaskUploadControlsRequireTheExperimentalWorkspaceFlag(bool experimental)
    {
        using var context = CreateContext(experimental);
        var page = context.Render<DatasetImportTaskPage>();
        Assert.Equal(experimental ? 1 : 0, page.FindAll("[data-dataset-import-panel]").Count);
        if (!experimental)
            Assert.Equal("/operate/resources/import", page.Find("a").GetAttribute("href"));
    }

    [Fact]
    public void EnabledTaskImportUsesTheV4HeadingAndPanel()
    {
        using var context = CreateV4ImportContext(experimental: true);
        var page = context.Render<DatasetImportTaskPage>();
        Assert.Equal("Import dataset", page.Find(".console-page-heading-v4 h1").TextContent);
        var panel = page.Find("[data-dataset-import-panel] > section.console-panel[aria-labelledby='dataset-import-file-heading']");
        Assert.Equal("Original file", panel.QuerySelector("h2")!.TextContent);
        foreach (var hook in new[] { "status", "destination", "source", "file", "progress", "check", "clear", "transfer", "submit", "recover", "pause", "cancel" })
            Assert.Single(panel.QuerySelectorAll($"[data-import-{hook}]"));
        CatalogAdminPreview.Capture("data-import-task", page.Markup);
    }

    [Fact]
    public void DisabledTaskImportUsesTheV4HeadingWithoutThePanel()
    {
        using var context = CreateV4ImportContext(experimental: false);
        var page = context.Render<DatasetImportTaskPage>();
        Assert.Equal("Import a file", page.Find(".console-page-heading-v4 h1").TextContent);
        Assert.Equal("/console/operate/resources/import", page.Find(".console-page-heading-actions a").GetAttribute("href"));
        Assert.Empty(page.FindAll("[data-dataset-import-panel]"));
        CatalogAdminPreview.Capture("data-import-task-off", page.Markup);
    }

    [Fact]
    public void DisabledTaskImportStaysInsideTheConsoleMount()
    {
        using var context = CreateContext(experimental: false);
        context.Services.AddSingleton<NavigationManager>(new MountedNavigationManager("/console/"));
        var page = context.Render<DatasetImportTaskPage>();
        Assert.Equal("/console/operate/resources/import", page.Find("a").GetAttribute("href"));
    }

    [Fact]
    public void FileImportPageDisplaysFormatDescriptionsAndRasterNote()
    {
        using var context = CreateContext(experimental: false);
        context.Services.AddSingleton<IConsoleFileImportOperation>(new DescribedFormatsOperation(new HonuaAdminImportFormats
        {
            SupportedExtensions = [".csv", ".zip"],
            FormatDescriptions = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [".ZIP"] = "Zipped Shapefile - contains .shp/.dbf/.shx/.prj components",
                [".csv"] = "Comma-separated values with geometry or coordinate columns",
                [".gpkg"] = "GeoPackage vector database"
            }
        }));

        var page = context.Render<OperateImportFilePage>();

        page.WaitForAssertion(() =>
        {
            var items = page.FindAll("[data-import-format-descriptions] li").Select(item => item.TextContent).ToArray();
            Assert.Equal(
                [
                    ".csv: Comma-separated values with geometry or coordinate columns",
                    ".zip: Zipped Shapefile - contains .shp/.dbf/.shx/.prj components",
                    ".gpkg: GeoPackage vector database"
                ],
                items);
            var note = page.Find("[data-import-raster-note]").TextContent;
            Assert.Contains(".tif", note, StringComparison.Ordinal);
            Assert.Contains(".tiff", note, StringComparison.Ordinal);
            Assert.Contains("/api/v1/admin/import/raster", note, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void FileImportPageHidesFormatDescriptionsListWhenNoneAreProvided()
    {
        using var context = CreateContext(experimental: false);
        context.Services.AddSingleton<IConsoleFileImportOperation>(new DescribedFormatsOperation(new HonuaAdminImportFormats
        {
            SupportedExtensions = [".geojson"]
        }));

        var page = context.Render<OperateImportFilePage>();

        page.WaitForAssertion(() =>
        {
            Assert.Contains("Supported: .geojson", page.Markup, StringComparison.Ordinal);
            Assert.Empty(page.FindAll("[data-import-format-descriptions]"));
            Assert.Single(page.FindAll("[data-import-raster-note]"));
        });
    }

    private sealed class DescribedFormatsOperation(HonuaAdminImportFormats formats) : IConsoleFileImportOperation
    {
        public Task<IReadOnlyList<string>> GetSupportedExtensionsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(formats.SupportedExtensions);

        public Task<HonuaAdminImportFormats> GetImportFormatsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(formats);

        public Task<ConsoleFileImportPreview> PreviewAsync(byte[] bytes, string fileName, CancellationToken cancellationToken = default, string? sourceLayer = null) =>
            throw new NotSupportedException();

        public Task<OperateSectionResult<HonuaAdminCoordinateSystemSearch>> SearchCoordinateSystemsAsync(string query, string authorityBinding, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ConsoleFileImportResult> ImportAsync(ConsoleFileImportCommand command, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ConsoleFileImportResult> ReadImportJobAsync(ConsoleFileImportResult pending, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private static BunitContext CreateV4ImportContext(bool experimental)
    {
        var context = CreateContext(experimental);
        context.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        context.Services.AddSingleton<NavigationManager>(new MountedNavigationManager("/console/"));
        return context;
    }

    private static BunitContext CreateContext(bool experimental)
    {
        var context = new BunitContext();
        context.AddConsoleNotifications();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Honua:Agent:WorkspaceApiEnabled"] = experimental.ToString()
            }).Build());
        return context;
    }
}
