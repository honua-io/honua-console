using Bunit;
using Honua.Console.Shell.Models;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Honua.Console.TestSupport;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed class ScenesPageRenderTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Presentation_UsesSharedFlagAndKeepsLinksInsideConsoleMount(bool enabled)
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ = new NumberCheckInterop(ctx);
        ctx.Services.AddSingleton<IConsoleSceneClient>(new InMemoryConsoleSceneClient());
        ctx.Services.AddSingleton(SceneTestCapabilities.Served());
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = enabled });
        ctx.Services.AddSingleton<NavigationManager>(new MountedNavigationManager("/console/", "operate"));
        var page = ctx.Render<OperateScenesPage>();

        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("a[href]")));
        Assert.Equal(enabled ? 1 : 0, page.FindAll(".console-page-heading-v4").Count);
        if (enabled)
        {
            Assert.Equal("Scenes", page.Find("h1").TextContent);
            Assert.NotEmpty(page.FindAll(".console-panel[aria-labelledby]"));
        }
        foreach (var link in page.FindAll("a[href]"))
        {
            Assert.StartsWith("/console/operate/", link.GetAttribute("href"));
        }
    }

    [Fact]
    public void DetailContext_TracksRouteChangesAndClearsOnDispose()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ = new NumberCheckInterop(ctx);
        ctx.Services.AddSingleton<IConsoleSceneClient>(new InMemoryConsoleSceneClient());
        ctx.Services.AddSingleton(SceneTestCapabilities.Served());
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        var registry = new ConsoleAgentContextRegistry();
        ctx.Services.AddSingleton(registry);
        var page = ctx.Render<OperateScenesPage>(p => p.Add(x => x.SceneId, "demo-pointcloud"));

        page.WaitForAssertion(() => Assert.Equal("/operate/scenes/demo-pointcloud", registry.Current.Route));
        Assert.NotEmpty(registry.Current.Filters["sceneId"]);
        page.Render(p => p.Add(x => x.SceneId, null));
        Assert.Empty(registry.Current.Filters);
        page.Dispose();
        Assert.Empty(registry.Current.Filters);
        Assert.Empty(registry.Current.Selection);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Scenes_WhenBound_RendersDiscoveryAndIngestForm(bool enabled)
    {
        using var ctx = new Bunit.BunitContext();
        _ = new NumberCheckInterop(ctx);
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = enabled });
        ctx.Services.AddSingleton<IConsoleSceneClient>(new InMemoryConsoleSceneClient());
        ctx.Services.AddSingleton(SceneTestCapabilities.Served());

        var page = ctx.Render<OperateScenesPage>();

        page.WaitForAssertion(
            () => Assert.Contains("data-scenes-table", page.Markup, StringComparison.Ordinal),
            TimeSpan.FromSeconds(5));
        // LAS ingest flow (upload -> result) is present.
        Assert.Contains("data-pointcloud-ingest", page.Markup, StringComparison.Ordinal);
        Assert.Contains("data-pointcloud-file", page.Markup, StringComparison.Ordinal);
        Assert.Contains("Demo point cloud", page.Markup, StringComparison.Ordinal);
        Assert.Equal("Actions", page.Find("[data-scenes-table] th:last-child").GetAttribute("aria-label"));
        if (enabled) Assert.Equal("Actions", page.Find("[data-scenes-table] th:last-child").TextContent);
        if (enabled) CatalogAdminPreview.Capture("scenes-list", page.Markup);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Scenes_WhenSceneSelected_RendersTilesetViewer(bool enabled)
    {
        using var ctx = new Bunit.BunitContext();
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = enabled });
        ctx.JSInterop.Mode = Bunit.JSRuntimeMode.Loose;
        _ = new NumberCheckInterop(ctx);
        ctx.Services.AddSingleton<IConsoleSceneClient>(new InMemoryConsoleSceneClient());
        ctx.Services.AddSingleton(SceneTestCapabilities.Served());

        var page = ctx.Render<OperateScenesPage>(parameters =>
            parameters.Add(p => p.SceneId, "demo-pointcloud"));

        page.WaitForAssertion(
            () => Assert.Contains("data-scene-viewer", page.Markup, StringComparison.Ordinal),
            TimeSpan.FromSeconds(5));
        // The resolved tileset.json serve route is surfaced to the viewer.
        Assert.Contains("/scenes/demo-pointcloud/tileset.json", page.Markup, StringComparison.Ordinal);
        if (enabled) CatalogAdminPreview.Capture("scenes-detail", page.Markup);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Scenes_MergedBuild_RendersMissingBindingThroughRealDi(bool enabled)
    {
        using var ctx = new Bunit.BunitContext();
        _ = new NumberCheckInterop(ctx);
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = enabled });
        ctx.Services.AddSingleton<IConsoleSceneClient, UnsupportedConsoleSceneClient>();
        ctx.Services.AddSingleton(SceneTestCapabilities.Served());

        var page = ctx.Render<OperateScenesPage>();

        page.WaitForAssertion(
            () => Assert.Contains("Temporarily unavailable", page.Markup, StringComparison.Ordinal),
            TimeSpan.FromSeconds(5));
        Assert.DoesNotContain("data-scenes-table", page.Markup, StringComparison.Ordinal);
        if (enabled) CatalogAdminPreview.Capture("scenes-missing", page.Markup);
    }
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Ingest_ClearsSubmittedDraftOnlyAfterSuccess(bool succeeds)
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ = new NumberCheckInterop(ctx);
        ctx.Services.AddSingleton<IConsoleSceneClient>(new InMemoryConsoleSceneClient());
        ctx.Services.AddSingleton(SceneTestCapabilities.Served());
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        var registry = new ConsoleAgentContextRegistry();
        ctx.Services.AddSingleton(registry);
        var page = ctx.Render<OperateScenesPage>();

        page.Find("[data-pointcloud-display-name]").Change("Survey");
        page.Find("[data-pointcloud-description]").Change("Uploaded survey");
        page.Find("[aria-label='Source CRS EPSG code']").Change("4326");
        page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText(succeeds ? "LAS sample" : string.Empty, "survey.las"));
        page.WaitForAssertion(() => Assert.Equal(4, registry.Current.Unsaved.ChangedFieldCount));
        page.Find("[data-pointcloud-ingest-button]").Click();

        page.WaitForAssertion(() => Assert.Equal(succeeds ? 0 : 4, registry.Current.Unsaved.ChangedFieldCount));
        Assert.Equal(0, registry.Current.Unsaved.PendingOperationCount);
        Assert.Equal(succeeds ? string.Empty : "Survey", page.Find("[data-pointcloud-display-name]").GetAttribute("value"));
        Assert.Equal(succeeds, page.Find("[data-pointcloud-ingest-button]").HasAttribute("disabled"));
        if (succeeds) Assert.Contains("Survey", page.Find("[data-scenes-table]").TextContent);
        CatalogAdminPreview.Capture(succeeds ? "scenes-ingest-success" : "scenes-ingest-error", page.Markup);
    }

    [Fact]
    public async Task Ingest_DisablesDraftControlsUntilPendingRequestCompletes()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ = new NumberCheckInterop(ctx);
        var client = new DelayedSceneClient();
        ctx.Services.AddSingleton<IConsoleSceneClient>(client);
        ctx.Services.AddSingleton(SceneTestCapabilities.Served());
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        var page = ctx.Render<OperateScenesPage>();
        page.Find("[data-pointcloud-display-name]").Change("Survey");
        page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText("LAS sample", "survey.las"));

        var pendingClick = page.Find("[data-pointcloud-ingest-button]").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        page.WaitForAssertion(() =>
        {
            Assert.True(client.Started);
            Assert.All(page.FindAll("[data-pointcloud-ingest] input"), input => Assert.True(input.HasAttribute("disabled")));
        });
        client.Complete();
        await pendingClick;

        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("[data-pointcloud-ingest-success]")));
        Assert.All(page.FindAll("[data-pointcloud-ingest] input"), input => Assert.False(input.HasAttribute("disabled")));
        Assert.Equal(string.Empty, page.Find("[data-pointcloud-display-name]").GetAttribute("value"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LeavingDuringIngestDoesNotRefreshDiscovery(bool enabled)
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ = new NumberCheckInterop(ctx);
        var client = new DelayedSceneClient();
        ctx.Services.AddSingleton<IConsoleSceneClient>(client);
        ctx.Services.AddSingleton(SceneTestCapabilities.Served());
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = enabled });
        var page = ctx.Render<OperateScenesPage>();
        page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText("LAS sample", "survey.las"));
        var pending = page.Find("[data-pointcloud-ingest-button]").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        page.WaitForAssertion(() => Assert.True(client.Started));

        await ctx.DisposeComponentsAsync();
        client.Complete();
        await pending;

        Assert.Equal(1, client.ListReads);
    }

    [Fact]
    public void SceneCatalogNotAdvertised_SaysNotAvailableAndReadsNothing()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ = new NumberCheckInterop(ctx);
        var client = new DelayedSceneClient();
        ctx.Services.AddSingleton<IConsoleSceneClient>(client);
        ctx.Services.AddSingleton<IConsoleCapabilityManifest>(new ConsoleCapabilityManifest());
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });

        var page = ctx.Render<OperateScenesPage>();

        Assert.Contains("3D scenes are not available on this install", page.Markup, StringComparison.Ordinal);
        Assert.Empty(page.FindAll("[data-pointcloud-file]"));
        Assert.Equal(0, client.ListReads);
    }

    [Fact]
    public void SceneCatalogAdvertisedAfterRender_ListsScenesOnce()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ = new NumberCheckInterop(ctx);
        var client = new DelayedSceneClient();
        var capabilities = new LateCapabilityManifest();
        ctx.Services.AddSingleton<IConsoleSceneClient>(client);
        ctx.Services.AddSingleton<IConsoleCapabilityManifest>(capabilities);
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        var page = ctx.Render<OperateScenesPage>();
        Assert.Equal(0, client.ListReads);

        capabilities.Advertise(ConsoleCapabilityKeys.SceneCatalog);
        capabilities.Advertise(ConsoleCapabilityKeys.ScenePointCloudIngest);

        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("[data-scenes-table]")));
        Assert.NotEmpty(page.FindAll("[data-pointcloud-file]"));
        Assert.Equal(1, client.ListReads);
    }

    [Fact]
    public void PointCloudIngestNotAdvertised_EmptyCatalogDoesNotPointAtTheUpload()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ = new NumberCheckInterop(ctx);
        ctx.Services.AddSingleton<IConsoleSceneClient>(new EmptySceneClient());
        ctx.Services.AddSingleton<IConsoleCapabilityManifest>(new ConsoleCapabilityManifest([ConsoleCapabilityKeys.SceneCatalog]));
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });

        var page = ctx.Render<OperateScenesPage>();

        page.WaitForAssertion(() => Assert.Contains("No scenes listed", page.Markup, StringComparison.Ordinal));
        Assert.DoesNotContain("Ingest a LAS point cloud above", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void PointCloudIngestNotAdvertised_HidesTheUploadButListsScenes()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ = new NumberCheckInterop(ctx);
        ctx.Services.AddSingleton<IConsoleSceneClient>(new InMemoryConsoleSceneClient());
        ctx.Services.AddSingleton<IConsoleCapabilityManifest>(new ConsoleCapabilityManifest([ConsoleCapabilityKeys.SceneCatalog]));
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });

        var page = ctx.Render<OperateScenesPage>();

        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("[data-scenes-table]")));
        Assert.Contains("Point cloud upload is not available on this install", page.Markup, StringComparison.Ordinal);
        Assert.Empty(page.FindAll("[data-pointcloud-file]"));
    }

    [Fact]
    public void PublishTabs_AreGatedByCapabilitiesAndShowExperimentalGeoVolumesLabel()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ = new NumberCheckInterop(ctx);
        ctx.Services.AddSingleton<IConsoleSceneClient>(new InMemoryConsoleSceneClient());
        ctx.Services.AddSingleton<IConsoleCapabilityManifest>(new ConsoleCapabilityManifest(
        [
            ConsoleCapabilityKeys.SceneCatalog,
            ConsoleCapabilityKeys.ScenePointCloudIngest,
            ConsoleCapabilityKeys.Serve3dTilesScene,
            ConsoleCapabilityKeys.SceneBimIngest,
            ConsoleCapabilityKeys.ServeI3sScene,
            ConsoleCapabilityKeys.Serve3dGeoVolumes
        ]));
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });

        var page = ctx.Render<OperateScenesPage>(p => p.Add(x => x.SceneId, "demo-pointcloud"));

        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("[data-scene-endpoints]")));
        Assert.NotNull(page.Find("[data-scene-endpoint='3dtiles']"));
        Assert.NotNull(page.Find("[data-scene-endpoint='i3s']"));
        Assert.NotNull(page.Find("[data-scene-endpoint='geovolumes']"));
        Assert.Contains("Experimental / Draft", page.Find("[data-scene-geovolumes-experimental]").TextContent, StringComparison.Ordinal);

        var tabs = page.FindAll("[role='tab']").Select(t => t.TextContent).ToArray();
        Assert.Equal(["Point cloud", "Generate from layer", "Archive / Model", "CityGML / BIM"], tabs);

        page.Find("#scene-tab-generate").Click();
        Assert.NotNull(page.Find("[data-scene-generate-panel]"));
        page.Find("#scene-tab-archive").Click();
        Assert.NotNull(page.Find("[data-scene-archive-panel]"));
        page.Find("#scene-tab-citygml").Click();
        Assert.NotNull(page.Find("[data-scene-citygml-panel]"));
    }

    [Fact]
    public void EndpointChips_HideI3sAndGeoVolumesWhenNotAdvertised()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ = new NumberCheckInterop(ctx);
        ctx.Services.AddSingleton<IConsoleSceneClient>(new InMemoryConsoleSceneClient());
        ctx.Services.AddSingleton(SceneTestCapabilities.Served());
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });

        var page = ctx.Render<OperateScenesPage>(p => p.Add(x => x.SceneId, "demo-pointcloud"));

        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("[data-scene-endpoint='3dtiles']")));
        Assert.Empty(page.FindAll("[data-scene-endpoint='i3s']"));
        Assert.Empty(page.FindAll("[data-scene-endpoint='geovolumes']"));
    }

    [Fact]
    public void DeactivateButton_ConfirmsBeforeRemovingScene()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ = new NumberCheckInterop(ctx);
        ctx.Services.AddSingleton<IConsoleSceneClient>(new InMemoryConsoleSceneClient());
        ctx.Services.AddSingleton(SceneTestCapabilities.Served());
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });

        var page = ctx.Render<OperateScenesPage>();
        page.WaitForElement("[data-scene-deactivate='demo-pointcloud']").Click();

        Assert.NotNull(page.WaitForElement("[data-console-confirm]"));
        page.Find("[data-console-confirm-accept]").Click();

        page.WaitForAssertion(() =>
        {
            Assert.Contains("was deactivated", page.Find("[data-scene-action-notice]").TextContent, StringComparison.Ordinal);
            Assert.Empty(page.FindAll("[data-scene-id='demo-pointcloud']"));
        });
    }

    [Fact]
    public void JobsPanel_RendersActiveJobsAndSupportsCancel()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ = new NumberCheckInterop(ctx);
        var client = new InMemoryConsoleSceneClient();
        client.AddJob(new SceneJobStatusResult
        {
            JobId = "job-active-1",
            SourceKind = "feature_layer",
            Status = "running",
            SceneId = "city-blocks",
            CreatedAt = DateTimeOffset.Parse("2026-12-25T10:00:00Z")
        });
        ctx.Services.AddSingleton<IConsoleSceneClient>(client);
        ctx.Services.AddSingleton(SceneTestCapabilities.Served());
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });

        var page = ctx.Render<OperateScenesPage>();

        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("[data-scene-job-id='job-active-1']")));
        page.Find("[data-scene-job-cancel='job-active-1']").Click();

        page.WaitForAssertion(() =>
            Assert.Contains("cancelled", page.Find("[data-scene-job-id='job-active-1']").TextContent, StringComparison.OrdinalIgnoreCase));
        Assert.Empty(page.FindAll("[data-scene-job-cancel='job-active-1']"));
    }

    [Fact]
    public void JobsPanel_CancelMissingJob_KeepsJobsPanelAndActiveJobsVisible()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ = new NumberCheckInterop(ctx);
        var client = new MissingCancelSceneClient();
        ctx.Services.AddSingleton<IConsoleSceneClient>(client);
        ctx.Services.AddSingleton(SceneTestCapabilities.Served());
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });

        var page = ctx.Render<OperateScenesPage>();

        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("[data-scene-job-id='job-active-1']")));
        page.Find("[data-scene-job-cancel='job-stale-1']").Click();

        page.WaitForAssertion(() =>
        {
            Assert.NotEmpty(page.FindAll("[data-scene-jobs]"));
            Assert.NotEmpty(page.FindAll("[data-scene-job-id='job-active-1']"));
            Assert.Contains("expired", page.Find("[data-scene-jobs-error]").TextContent, StringComparison.OrdinalIgnoreCase);
        });
    }

    private sealed class MissingCancelSceneClient : IConsoleSceneClient
    {
        private readonly InMemoryConsoleSceneClient _inner = new();
        private readonly List<SceneJobStatusResult> _jobs =
        [
            new() { JobId = "job-stale-1", SourceKind = "feature_layer", Status = "running", SceneId = "stale", CreatedAt = DateTimeOffset.Parse("2026-12-25T10:00:00Z") },
            new() { JobId = "job-active-1", SourceKind = "feature_layer", Status = "queued", SceneId = "active", CreatedAt = DateTimeOffset.Parse("2026-12-25T10:01:00Z") }
        ];
        public Task<SceneReadResult<SceneListResponse>> ListScenesAsync(CancellationToken cancellationToken = default) => _inner.ListScenesAsync(cancellationToken);
        public Task<SceneReadResult<IReadOnlyList<SceneDatasetSummary>>> ListDatasetsAsync(CancellationToken cancellationToken = default) => _inner.ListDatasetsAsync(cancellationToken);
        public Task<SceneReadResult<PointCloudIngestResult>> IngestPointCloudAsync(PointCloudIngestRequest request, CancellationToken cancellationToken = default) => _inner.IngestPointCloudAsync(request, cancellationToken);
        public Task<SceneReadResult<SceneArchiveIngestResult>> IngestArchiveAsync(SceneArchiveIngestRequest request, CancellationToken cancellationToken = default) => _inner.IngestArchiveAsync(request, cancellationToken);
        public Task<SceneReadResult<SceneModelIngestResult>> IngestModelAsync(SceneModelIngestRequest request, CancellationToken cancellationToken = default) => _inner.IngestModelAsync(request, cancellationToken);
        public Task<SceneReadResult<CityGmlIngestResult>> IngestCityGmlAsync(CityGmlIngestRequest request, CancellationToken cancellationToken = default) => _inner.IngestCityGmlAsync(request, cancellationToken);
        public Task<SceneReadResult<GenerateSceneResult>> GenerateSceneAsync(GenerateSceneRequest request, CancellationToken cancellationToken = default) => _inner.GenerateSceneAsync(request, cancellationToken);
        public Task<SceneReadResult<IReadOnlyList<SceneJobStatusResult>>> ListJobsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(SceneReadResult<IReadOnlyList<SceneJobStatusResult>>.Ok(_jobs.ToList()));
        public Task<SceneReadResult<SceneJobStatusResult>> GetJobAsync(string jobId, CancellationToken cancellationToken = default) =>
            Task.FromResult(SceneReadResult<SceneJobStatusResult>.Denied(SceneReadStatus.Missing, "Job expired."));
        public Task<SceneReadResult<bool>> CancelJobAsync(string jobId, CancellationToken cancellationToken = default) =>
            Task.FromResult(SceneReadResult<bool>.Denied(SceneReadStatus.Missing, "Job expired."));
        public Task<SceneReadResult<bool>> DeactivateSceneAsync(Guid datasetId, CancellationToken cancellationToken = default) => _inner.DeactivateSceneAsync(datasetId, cancellationToken);
        public Task<string?> ResolveTilesetUrlAsync(string sceneId, CancellationToken cancellationToken = default) => _inner.ResolveTilesetUrlAsync(sceneId, cancellationToken);
        public Task<string?> ResolveI3sUrlAsync(string sceneId, CancellationToken cancellationToken = default) => _inner.ResolveI3sUrlAsync(sceneId, cancellationToken);
        public Task<string?> ResolveGeoVolumesUrlAsync(string sceneId, CancellationToken cancellationToken = default) => _inner.ResolveGeoVolumesUrlAsync(sceneId, cancellationToken);
    }

    private sealed class EmptySceneClient : IConsoleSceneClient
    {
        public Task<SceneReadResult<SceneListResponse>> ListScenesAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(SceneReadResult<SceneListResponse>.Ok(new SceneListResponse()));
        public Task<SceneReadResult<IReadOnlyList<SceneDatasetSummary>>> ListDatasetsAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(SceneReadResult<IReadOnlyList<SceneDatasetSummary>>.Ok([]));
        public Task<string?> ResolveTilesetUrlAsync(string sceneId, CancellationToken cancellationToken = default)
            => Task.FromResult<string?>(null);
        public Task<string?> ResolveI3sUrlAsync(string sceneId, CancellationToken cancellationToken = default)
            => Task.FromResult<string?>(null);
        public Task<string?> ResolveGeoVolumesUrlAsync(string sceneId, CancellationToken cancellationToken = default)
            => Task.FromResult<string?>(null);
        public Task<SceneReadResult<PointCloudIngestResult>> IngestPointCloudAsync(
            PointCloudIngestRequest request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<SceneReadResult<SceneArchiveIngestResult>> IngestArchiveAsync(
            SceneArchiveIngestRequest request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<SceneReadResult<SceneModelIngestResult>> IngestModelAsync(
            SceneModelIngestRequest request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<SceneReadResult<CityGmlIngestResult>> IngestCityGmlAsync(
            CityGmlIngestRequest request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<SceneReadResult<GenerateSceneResult>> GenerateSceneAsync(
            GenerateSceneRequest request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<SceneReadResult<IReadOnlyList<SceneJobStatusResult>>> ListJobsAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(SceneReadResult<IReadOnlyList<SceneJobStatusResult>>.Denied(SceneReadStatus.Unsupported, "unsupported"));
        public Task<SceneReadResult<SceneJobStatusResult>> GetJobAsync(string jobId, CancellationToken cancellationToken = default)
            => Task.FromResult(SceneReadResult<SceneJobStatusResult>.Denied(SceneReadStatus.Unsupported, "unsupported"));
        public Task<SceneReadResult<bool>> CancelJobAsync(string jobId, CancellationToken cancellationToken = default)
            => Task.FromResult(SceneReadResult<bool>.Denied(SceneReadStatus.Unsupported, "unsupported"));
        public Task<SceneReadResult<bool>> DeactivateSceneAsync(Guid datasetId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    private sealed class LateCapabilityManifest : IConsoleCapabilityManifest
    {
        private readonly HashSet<string> _advertised = new(StringComparer.Ordinal);
        public event Action? Changed;
        public Task RefreshAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public bool IsAdvertised(string capabilityKey) => _advertised.Contains(capabilityKey);
        public void Advertise(string capabilityKey)
        {
            _advertised.Add(capabilityKey);
            Changed?.Invoke();
        }
    }

    private sealed class DelayedSceneClient : IConsoleSceneClient
    {
        private readonly InMemoryConsoleSceneClient _inner = new();
        private readonly TaskCompletionSource _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int ListReads { get; private set; }
        public bool Started { get; private set; }
        public void Complete() => _completion.SetResult();
        public Task<SceneReadResult<SceneListResponse>> ListScenesAsync(CancellationToken cancellationToken = default)
        {
            ListReads++;
            return _inner.ListScenesAsync(cancellationToken);
        }
        public Task<SceneReadResult<IReadOnlyList<SceneDatasetSummary>>> ListDatasetsAsync(CancellationToken cancellationToken = default)
            => _inner.ListDatasetsAsync(cancellationToken);
        public Task<string?> ResolveTilesetUrlAsync(string sceneId, CancellationToken cancellationToken = default)
            => _inner.ResolveTilesetUrlAsync(sceneId, cancellationToken);
        public Task<string?> ResolveI3sUrlAsync(string sceneId, CancellationToken cancellationToken = default)
            => _inner.ResolveI3sUrlAsync(sceneId, cancellationToken);
        public Task<string?> ResolveGeoVolumesUrlAsync(string sceneId, CancellationToken cancellationToken = default)
            => _inner.ResolveGeoVolumesUrlAsync(sceneId, cancellationToken);
        public async Task<SceneReadResult<PointCloudIngestResult>> IngestPointCloudAsync(
            PointCloudIngestRequest request, CancellationToken cancellationToken = default)
        {
            Started = true;
            await _completion.Task.WaitAsync(cancellationToken);
            return await _inner.IngestPointCloudAsync(request, cancellationToken);
        }
        public Task<SceneReadResult<SceneArchiveIngestResult>> IngestArchiveAsync(
            SceneArchiveIngestRequest request, CancellationToken cancellationToken = default)
            => _inner.IngestArchiveAsync(request, cancellationToken);
        public Task<SceneReadResult<SceneModelIngestResult>> IngestModelAsync(
            SceneModelIngestRequest request, CancellationToken cancellationToken = default)
            => _inner.IngestModelAsync(request, cancellationToken);
        public Task<SceneReadResult<CityGmlIngestResult>> IngestCityGmlAsync(
            CityGmlIngestRequest request, CancellationToken cancellationToken = default)
            => _inner.IngestCityGmlAsync(request, cancellationToken);
        public Task<SceneReadResult<GenerateSceneResult>> GenerateSceneAsync(
            GenerateSceneRequest request, CancellationToken cancellationToken = default)
            => _inner.GenerateSceneAsync(request, cancellationToken);
        public Task<SceneReadResult<IReadOnlyList<SceneJobStatusResult>>> ListJobsAsync(CancellationToken cancellationToken = default)
            => _inner.ListJobsAsync(cancellationToken);
        public Task<SceneReadResult<SceneJobStatusResult>> GetJobAsync(string jobId, CancellationToken cancellationToken = default)
            => _inner.GetJobAsync(jobId, cancellationToken);
        public Task<SceneReadResult<bool>> CancelJobAsync(string jobId, CancellationToken cancellationToken = default)
            => _inner.CancelJobAsync(jobId, cancellationToken);
        public Task<SceneReadResult<bool>> DeactivateSceneAsync(Guid datasetId, CancellationToken cancellationToken = default)
            => _inner.DeactivateSceneAsync(datasetId, cancellationToken);
    }

}
