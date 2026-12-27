using System.Globalization;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.JSInterop;

namespace Honua.Console.Shell.Pages;

public partial class OperateScenesPage
{
    private const string TabPointCloud = "scene-tab-pointcloud";
    private const string PanelPointCloud = "scene-panel-pointcloud";
    private const string TabGenerate = "scene-tab-generate";
    private const string PanelGenerate = "scene-panel-generate";
    private const string TabArchive = "scene-tab-archive";
    private const string PanelArchive = "scene-panel-archive";
    private const string TabCityGml = "scene-tab-citygml";
    private const string PanelCityGml = "scene-panel-citygml";

    private string _activePublishTab = TabPointCloud;

    // Generate from feature layer state.
    private int? _genLayerId;
    private string _genSceneId = string.Empty;
    private string _genDisplayName = string.Empty;
    private string _genDescription = string.Empty;
    private int? _genMaxFeatureCount;
    private string _genVerticalUnit = string.Empty;
    private bool _genAsync;
    private bool _generating;
    private SceneReadResult<GenerateSceneResult>? _generateResult;

    // Archive / Model upload state.
    private string _archiveMode = "archive";
    private int _archiveFileInputKey;
    private IBrowserFile? _archiveFile;
    private string _archiveSceneId = string.Empty;
    private string _archiveDisplayName = string.Empty;
    private string _archiveDescription = string.Empty;
    private string _archiveTilesetFileName = string.Empty;
    private bool _archiveRequiresAuth = true;
    private double _modelLongitude;
    private double _modelLatitude;
    private double _modelHeight;
    private double _modelScale = 1.0;
    private bool _archiveIngesting;
    private SceneReadResult<SceneArchiveIngestResult>? _archiveResult;
    private SceneReadResult<SceneModelIngestResult>? _modelResult;

    // CityGML / BIM upload state.
    private int _cityGmlFileInputKey;
    private IBrowserFile? _cityGmlFile;
    private string _cityGmlSceneId = string.Empty;
    private string _cityGmlDisplayName = string.Empty;
    private string _cityGmlDescription = string.Empty;
    private bool _cityGmlRequiresAuth = true;
    private bool _cityGmlIngesting;
    private SceneReadResult<CityGmlIngestResult>? _cityGmlResult;

    private bool Serve3dTiles => Capabilities.IsAdvertised(ConsoleCapabilityKeys.Serve3dTilesScene);
    private bool CityGmlUploadServed => Capabilities.IsAdvertised(ConsoleCapabilityKeys.SceneBimIngest);
    private bool ServeI3s => Capabilities.IsAdvertised(ConsoleCapabilityKeys.ServeI3sScene);
    private bool ServeGeoVolumes => Capabilities.IsAdvertised(ConsoleCapabilityKeys.Serve3dGeoVolumes);

    private IReadOnlyList<ConsoleTab> BuildPublishTabs()
    {
        var tabs = new List<ConsoleTab>(4);
        if (PointCloudUploadServed) tabs.Add(new(TabPointCloud, "Point cloud", PanelPointCloud));
        if (Serve3dTiles) tabs.Add(new(TabGenerate, "Generate from layer", PanelGenerate));
        if (Serve3dTiles) tabs.Add(new(TabArchive, "Archive / Model", PanelArchive));
        if (CityGmlUploadServed) tabs.Add(new(TabCityGml, "CityGML / BIM", PanelCityGml));
        return tabs;
    }

    private string ResolveActiveTab(IReadOnlyList<ConsoleTab> tabs)
    {
        if (tabs.Count == 0) return string.Empty;
        if (tabs.Any(tab => tab.Id == _activePublishTab)) return _activePublishTab;
        _activePublishTab = tabs[0].Id;
        return _activePublishTab;
    }

    private void OnArchiveFileSelected(InputFileChangeEventArgs args)
    {
        _archiveFile = args.FileCount > 0 ? args.File : null;
        _archiveResult = null;
        _modelResult = null;
    }

    private void OnCityGmlFileSelected(InputFileChangeEventArgs args)
    {
        _cityGmlFile = args.FileCount > 0 ? args.File : null;
        _cityGmlResult = null;
    }

    private async Task GenerateSceneAsync()
    {
        if (_disposed || _generating) return;
        if (_genLayerId is not > 0)
        {
            _generateResult = SceneReadResult<GenerateSceneResult>.Denied(
                SceneReadStatus.InvalidInput, "Enter a positive layer ID to generate a 3D scene.");
            return;
        }

        _generating = true;
        _generateResult = null;
        try
        {
            var request = new GenerateSceneRequest
            {
                LayerId = _genLayerId.Value,
                SceneId = NullIfBlank(_genSceneId),
                DisplayName = NullIfBlank(_genDisplayName),
                Description = NullIfBlank(_genDescription),
                MaxFeatureCount = _genMaxFeatureCount is > 0 ? _genMaxFeatureCount : null,
                VerticalUnit = NullIfBlank(_genVerticalUnit),
                Async = _genAsync && _jobsSupported
            };
            _generateResult = await Scenes.GenerateSceneAsync(request).ConfigureAwait(false);
            if (_disposed || !_generateResult.IsOk) return;
            await (_generateResult.Value?.AcceptedJob is not null ? RefreshQueuedJobsAsync() : RefreshPublishedCatalogAsync()).ConfigureAwait(false);
        }
        finally
        {
            _generating = false;
        }
    }

    private async Task IngestArchiveOrModelAsync()
    {
        if (_disposed || _archiveFile is null || _archiveIngesting) return;
        _archiveIngesting = true;
        _archiveResult = null;
        _modelResult = null;
        var selected = _archiveFile;
        var mode = _archiveMode;
        try
        {
            if (await ReadFileAsync(selected).ConfigureAwait(false) is not { } content)
            {
                SetArchiveReadFailure(mode, "The selected file could not be read for upload.");
                return;
            }
            if (_disposed) return;

            var task = mode == "model"
                ? IngestModelFileAsync(selected.Name, content)
                : IngestArchiveFileAsync(selected.Name, content);
            await task.ConfigureAwait(false);
        }
        finally
        {
            _archiveIngesting = false;
        }
    }

    private void SetArchiveReadFailure(string mode, string message)
    {
        if (mode == "model")
        {
            _modelResult = SceneReadResult<SceneModelIngestResult>.Denied(SceneReadStatus.InvalidInput, message);
            return;
        }
        _archiveResult = SceneReadResult<SceneArchiveIngestResult>.Denied(SceneReadStatus.InvalidInput, message);
    }

    private async Task IngestModelFileAsync(string fileName, byte[] content)
    {
        _modelResult = await Scenes.IngestModelAsync(new SceneModelIngestRequest
        {
            Content = content,
            FileName = fileName,
            Longitude = _modelLongitude,
            Latitude = _modelLatitude,
            Height = _modelHeight,
            Scale = _modelScale > 0 ? _modelScale : 1.0,
            SceneId = NullIfBlank(_archiveSceneId),
            DisplayName = NullIfBlank(_archiveDisplayName),
            Description = NullIfBlank(_archiveDescription),
            RequiresAuth = _archiveRequiresAuth
        }).ConfigureAwait(false);
        if (_disposed || !_modelResult.IsOk) return;
        ClearArchiveSelection();
        await (_modelResult.Value?.AcceptedJob is not null ? RefreshQueuedJobsAsync() : RefreshPublishedCatalogAsync()).ConfigureAwait(false);
    }

    private async Task IngestArchiveFileAsync(string fileName, byte[] content)
    {
        _archiveResult = await Scenes.IngestArchiveAsync(new SceneArchiveIngestRequest
        {
            Content = content,
            FileName = fileName,
            SceneId = NullIfBlank(_archiveSceneId),
            DisplayName = NullIfBlank(_archiveDisplayName),
            Description = NullIfBlank(_archiveDescription),
            TilesetFileName = NullIfBlank(_archiveTilesetFileName),
            RequiresAuth = _archiveRequiresAuth
        }).ConfigureAwait(false);
        if (_disposed || !_archiveResult.IsOk) return;
        ClearArchiveSelection();
        await (_archiveResult.Value?.AcceptedJob is not null ? RefreshQueuedJobsAsync() : RefreshPublishedCatalogAsync()).ConfigureAwait(false);
    }

    private void ClearArchiveSelection()
    {
        _archiveFile = null;
        _archiveFileInputKey++;
    }

    private async Task IngestCityGmlAsync()
    {
        if (_disposed || _cityGmlFile is null || _cityGmlIngesting) return;
        _cityGmlIngesting = true;
        _cityGmlResult = null;
        var selected = _cityGmlFile;
        try
        {
            if (await ReadFileAsync(selected).ConfigureAwait(false) is not { } content)
            {
                _cityGmlResult = SceneReadResult<CityGmlIngestResult>.Denied(
                    SceneReadStatus.InvalidInput, "The selected file could not be read for upload.");
                return;
            }
            if (_disposed) return;

            _cityGmlResult = await Scenes.IngestCityGmlAsync(new CityGmlIngestRequest
            {
                Content = content,
                FileName = selected.Name,
                SceneId = NullIfBlank(_cityGmlSceneId),
                DisplayName = NullIfBlank(_cityGmlDisplayName),
                Description = NullIfBlank(_cityGmlDescription),
                RequiresAuth = _cityGmlRequiresAuth
            }).ConfigureAwait(false);
            if (!_disposed && _cityGmlResult.IsOk)
            {
                _cityGmlFile = null;
                _cityGmlFileInputKey++;
                await (_cityGmlResult.Value?.AcceptedJob is not null ? RefreshQueuedJobsAsync() : RefreshPublishedCatalogAsync()).ConfigureAwait(false);
            }
        }
        finally
        {
            _cityGmlIngesting = false;
        }
    }

    private Task RefreshAfterPointCloudIngestAsync() =>
        _ingestResult?.Value?.AcceptedJob is not null ? RefreshQueuedJobsAsync() : RefreshPublishedCatalogAsync();

    private Task RefreshQueuedJobsAsync() => LoadJobsAsync();

    private async Task RefreshPublishedCatalogAsync()
    {
        await ReadScenesAsync().ConfigureAwait(false);
        await LoadDatasetsAsync().ConfigureAwait(false);
    }

    private static string? NullIfBlank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
