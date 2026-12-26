using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

// Test-only. Opt in from tests; this is not the DI default.
public sealed class InMemoryConsoleSceneClient : IConsoleSceneClient
{
    private readonly List<SceneSummary> _scenes;
    private readonly Dictionary<string, Guid> _datasetIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<SceneJobStatusResult> _jobs = [];
    private readonly string _baseUrl;

    public InMemoryConsoleSceneClient(
        IEnumerable<SceneSummary>? scenes = null,
        string baseUrl = "https://example.honua.local")
    {
        _scenes = scenes?.ToList() ?? CreateSeed();
        _baseUrl = baseUrl.TrimEnd('/');
        foreach (var scene in _scenes)
        {
            _datasetIds[scene.Id] = Guid.NewGuid();
        }
    }

    public Task<SceneReadResult<SceneListResponse>> ListScenesAsync(
        CancellationToken cancellationToken = default) =>
        Task.FromResult(SceneReadResult<SceneListResponse>.Ok(
            new SceneListResponse { Scenes = _scenes.ToList() }));

    public Task<SceneReadResult<IReadOnlyList<SceneDatasetSummary>>> ListDatasetsAsync(
        CancellationToken cancellationToken = default)
    {
        var items = _scenes.Select(scene => new SceneDatasetSummary
        {
            DatasetId = EnsureDatasetId(scene.Id),
            Id = scene.Id,
            Name = scene.Name,
            Description = scene.Description,
            ServingFormat = scene.ServingFormat ?? "3d-tiles",
            ContentKind = scene.ContentKind ?? "unclassified",
            Status = "active",
            Revision = 1,
            CreatedAt = scene.UpdatedAt ?? DateTimeOffset.UtcNow,
            UpdatedAt = scene.UpdatedAt
        }).ToList();
        return Task.FromResult(SceneReadResult<IReadOnlyList<SceneDatasetSummary>>.Ok(items));
    }

    public Task<SceneReadResult<PointCloudIngestResult>> IngestPointCloudAsync(
        PointCloudIngestRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Content.Length == 0)
        {
            return Task.FromResult(SceneReadResult<PointCloudIngestResult>.Denied(
                SceneReadStatus.InvalidInput, "Select a non-empty LAS point cloud to ingest."));
        }

        var sceneId = NextSceneId("pc");
        var result = new PointCloudIngestResult
        {
            SceneId = sceneId,
            TilesetUrl = $"{_baseUrl}/scenes/{sceneId}/tileset.json",
            PointCount = Math.Max(1, request.Content.Length / 34),
            TileCount = 4,
            HasColor = true,
            BoundingRegionDegrees = [-122.5, 37.7, -122.4, 37.8]
        };
        AddScene(new SeedScene { Id = sceneId, Name = request.DisplayName ?? request.FileName, Description = request.Description, Capabilities = ["3dtiles", "pointcloud"], ContentKind = "point-cloud" });
        return Task.FromResult(SceneReadResult<PointCloudIngestResult>.Ok(result));
    }

    public Task<SceneReadResult<SceneArchiveIngestResult>> IngestArchiveAsync(
        SceneArchiveIngestRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Content.Length == 0)
        {
            return Task.FromResult(SceneReadResult<SceneArchiveIngestResult>.Denied(
                SceneReadStatus.InvalidInput, "Select a non-empty 3D Tiles ZIP or 3TZ archive to ingest."));
        }

        var sceneId = string.IsNullOrWhiteSpace(request.SceneId) ? NextSceneId("arc") : request.SceneId;
        var result = new SceneArchiveIngestResult
        {
            SceneId = sceneId,
            TilesetUrl = $"{_baseUrl}/scenes/{sceneId}/tileset.json",
            I3sUrl = $"{_baseUrl}/scenes/{sceneId}/SceneServer",
            TilesetFileName = request.TilesetFileName ?? "tileset.json",
            FileCount = 3,
            TotalBytes = request.Content.Length
        };
        AddScene(new SeedScene { Id = sceneId, Name = request.DisplayName ?? request.FileName, Description = request.Description, Capabilities = ["3dtiles"], ContentKind = "hosted-archive" });
        return Task.FromResult(SceneReadResult<SceneArchiveIngestResult>.Ok(result));
    }

    public Task<SceneReadResult<SceneModelIngestResult>> IngestModelAsync(
        SceneModelIngestRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Content.Length == 0)
        {
            return Task.FromResult(SceneReadResult<SceneModelIngestResult>.Denied(
                SceneReadStatus.InvalidInput, "Select a non-empty GLB, glTF, or OBJ model to ingest."));
        }

        var sceneId = string.IsNullOrWhiteSpace(request.SceneId) ? NextSceneId("mdl") : request.SceneId;
        var result = new SceneModelIngestResult
        {
            SceneId = sceneId,
            TilesetUrl = $"{_baseUrl}/scenes/{sceneId}/tileset.json",
            I3sUrl = $"{_baseUrl}/scenes/{sceneId}/SceneServer",
            SourceFormat = Path.GetExtension(request.FileName).TrimStart('.').ToLowerInvariant(),
            ByteSize = request.Content.Length,
            BoundingRegionDegrees = [request.Longitude - 0.001, request.Latitude - 0.001, request.Longitude + 0.001, request.Latitude + 0.001],
            MaxHeightMeters = request.Height + 10
        };
        AddScene(new SeedScene { Id = sceneId, Name = request.DisplayName ?? request.FileName, Description = request.Description, Capabilities = ["3dtiles", "model"], ContentKind = "model" });
        return Task.FromResult(SceneReadResult<SceneModelIngestResult>.Ok(result));
    }

    public Task<SceneReadResult<CityGmlIngestResult>> IngestCityGmlAsync(
        CityGmlIngestRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Content.Length == 0)
        {
            return Task.FromResult(SceneReadResult<CityGmlIngestResult>.Denied(
                SceneReadStatus.InvalidInput, "Select a non-empty CityGML (.gml/.xml) file to ingest."));
        }

        var sceneId = string.IsNullOrWhiteSpace(request.SceneId) ? NextSceneId("bim") : request.SceneId;
        var result = new CityGmlIngestResult
        {
            SceneId = sceneId,
            TilesetUrl = $"{_baseUrl}/scenes/{sceneId}/tileset.json",
            BuildingCount = 1,
            SurfaceCount = 6,
            TileCount = 1,
            Disciplines = ["Architectural"],
            BoundingRegionDegrees = [-122.5, 37.7, -122.4, 37.8]
        };
        AddScene(new SeedScene { Id = sceneId, Name = request.DisplayName ?? request.FileName, Description = request.Description, Capabilities = ["3dtiles", "bim"], ContentKind = "building" });
        return Task.FromResult(SceneReadResult<CityGmlIngestResult>.Ok(result));
    }

    public Task<SceneReadResult<GenerateSceneResult>> GenerateSceneAsync(
        GenerateSceneRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.LayerId <= 0)
        {
            return Task.FromResult(SceneReadResult<GenerateSceneResult>.Denied(
                SceneReadStatus.InvalidInput, "Enter a positive layer ID to generate a 3D scene."));
        }

        var sceneId = string.IsNullOrWhiteSpace(request.SceneId) ? NextSceneId("gen") : request.SceneId;
        if (request.Async)
        {
            return Task.FromResult(SceneReadResult<GenerateSceneResult>.Ok(QueueGeneratedScene(sceneId)));
        }

        var result = new GenerateSceneResult
        {
            SceneId = sceneId,
            IntentId = Guid.NewGuid().ToString("N"),
            ServiceId = $"svc-{sceneId}",
            TilesetUrl = $"{_baseUrl}/scenes/{sceneId}/tileset.json",
            FeatureCount = 24,
            TileCount = 2,
            BoundingRegionDegrees = [-122.5, 37.7, -122.4, 37.8],
            GeometricError = 12.5
        };
        AddScene(new SeedScene { Id = sceneId, Name = request.DisplayName ?? $"Layer {request.LayerId} scene", Description = request.Description, Capabilities = ["3dtiles"], ContentKind = "feature-layer" });
        return Task.FromResult(SceneReadResult<GenerateSceneResult>.Ok(result));
    }

    public Task<SceneReadResult<IReadOnlyList<SceneJobStatusResult>>> ListJobsAsync(
        CancellationToken cancellationToken = default) =>
        Task.FromResult(SceneReadResult<IReadOnlyList<SceneJobStatusResult>>.Ok(_jobs.ToList()));

    public Task<SceneReadResult<SceneJobStatusResult>> GetJobAsync(
        string jobId,
        CancellationToken cancellationToken = default)
    {
        var job = _jobs.FirstOrDefault(item => string.Equals(item.JobId, jobId, StringComparison.Ordinal));
        return Task.FromResult(job is null
            ? SceneReadResult<SceneJobStatusResult>.Denied(SceneReadStatus.Missing, "Async scene job was not found.")
            : SceneReadResult<SceneJobStatusResult>.Ok(job));
    }

    public Task<SceneReadResult<bool>> CancelJobAsync(
        string jobId,
        CancellationToken cancellationToken = default)
    {
        var index = _jobs.FindIndex(item => string.Equals(item.JobId, jobId, StringComparison.Ordinal));
        if (index < 0)
        {
            return Task.FromResult(SceneReadResult<bool>.Denied(SceneReadStatus.Missing, "Async scene job was not found."));
        }

        _jobs[index] = _jobs[index] with { Status = "cancelled", CompletedAt = DateTimeOffset.UtcNow };
        return Task.FromResult(SceneReadResult<bool>.Ok(true));
    }

    public Task<SceneReadResult<bool>> DeactivateSceneAsync(
        Guid datasetId,
        CancellationToken cancellationToken = default)
    {
        var match = _datasetIds.FirstOrDefault(entry => entry.Value == datasetId);
        if (string.IsNullOrEmpty(match.Key))
        {
            return Task.FromResult(SceneReadResult<bool>.Denied(SceneReadStatus.Missing, "Scene dataset not found."));
        }

        _scenes.RemoveAll(scene => string.Equals(scene.Id, match.Key, StringComparison.OrdinalIgnoreCase));
        _datasetIds.Remove(match.Key);
        return Task.FromResult(SceneReadResult<bool>.Ok(true));
    }

    public Task<string?> ResolveTilesetUrlAsync(
        string sceneId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<string?>(string.IsNullOrWhiteSpace(sceneId)
            ? null
            : $"{_baseUrl}/scenes/{Uri.EscapeDataString(sceneId)}/tileset.json");

    public Task<string?> ResolveI3sUrlAsync(
        string sceneId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<string?>(string.IsNullOrWhiteSpace(sceneId)
            ? null
            : $"{_baseUrl}/scenes/{Uri.EscapeDataString(sceneId)}/SceneServer");

    public Task<string?> ResolveGeoVolumesUrlAsync(
        string sceneId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<string?>(string.IsNullOrWhiteSpace(sceneId)
            ? null
            : $"{_baseUrl}/ogc/geovolumes/collections/{Uri.EscapeDataString(sceneId)}");

    public void AddJob(SceneJobStatusResult job) => _jobs.Insert(0, job);

    private GenerateSceneResult QueueGeneratedScene(string sceneId)
    {
        var job = new SceneJobStatusResult
        {
            JobId = $"job-{Guid.NewGuid():N}"[..12],
            SourceKind = "feature_layer",
            Status = "queued",
            SceneId = sceneId,
            StatusUrl = $"{_baseUrl}/api/v1/admin/scenes/jobs/queued",
            CreatedAt = DateTimeOffset.UtcNow
        };
        _jobs.Insert(0, job);
        return new GenerateSceneResult
        {
            SceneId = sceneId,
            AcceptedJob = new SceneJobAcceptedResult
            {
                JobId = job.JobId,
                Status = job.Status,
                SourceKind = job.SourceKind,
                SceneId = sceneId,
                StatusUrl = job.StatusUrl,
                CreatedAt = job.CreatedAt
            }
        };
    }

    private Guid EnsureDatasetId(string sceneId)
    {
        if (!_datasetIds.TryGetValue(sceneId, out var id))
        {
            id = Guid.NewGuid();
            _datasetIds[sceneId] = id;
        }
        return id;
    }

    private void AddScene(SeedScene seed)
    {
        _datasetIds[seed.Id] = Guid.NewGuid();
        _scenes.Add(new SceneSummary
        {
            Id = seed.Id,
            Name = seed.Name,
            Description = seed.Description,
            ServingFormat = "3d-tiles",
            ContentKind = seed.ContentKind,
            TilesetUrl = $"{_baseUrl}/scenes/{seed.Id}/tileset.json",
            Bounds = new SceneBounds { West = -122.5, South = 37.7, East = -122.4, North = 37.8 },
            Capabilities = seed.Capabilities,
            UpdatedAt = DateTimeOffset.UtcNow
        });
    }

    private static string NextSceneId(string prefix) => $"{prefix}-{Guid.NewGuid():N}"[..(prefix.Length + 9)];

    private static List<SceneSummary> CreateSeed() =>
    [
        new SceneSummary
        {
            Id = "demo-pointcloud",
            Name = "Demo point cloud",
            Description = "Synthetic LAS-derived 3D Tiles point cloud.",
            ServingFormat = "3d-tiles",
            ContentKind = "point-cloud",
            TilesetUrl = "https://example.honua.local/scenes/demo-pointcloud/tileset.json",
            Bounds = new SceneBounds { West = -122.5, South = 37.7, East = -122.4, North = 37.8 },
            Capabilities = ["3dtiles", "pointcloud"],
            UpdatedAt = DateTimeOffset.UtcNow
        }
    ];

    private sealed class SeedScene
    {
        public required string Id { get; init; }
        public required string Name { get; init; }
        public string? Description { get; init; }
        public required IReadOnlyList<string> Capabilities { get; init; }
        public required string ContentKind { get; init; }
    }
}
