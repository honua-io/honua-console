using System.Net;
using System.Text;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.Shell.Tests;

public sealed class ConsoleSceneClientTests
{
    [Theory]
    [InlineData(HttpStatusCode.NotFound, SceneReadStatus.Unsupported)]
    [InlineData(HttpStatusCode.NotImplemented, SceneReadStatus.Unsupported)]
    [InlineData(HttpStatusCode.Forbidden, SceneReadStatus.Forbidden)]
    [InlineData(HttpStatusCode.InternalServerError, SceneReadStatus.Unavailable)]
    public async Task DiscoveryDistinguishesAbsentFeatureFromServerErrors(HttpStatusCode status, SceneReadStatus expected)
    {
        var client = CreateClient(new RecordingHandler(_ => new HttpResponseMessage(status)));
        var result = await client.ListScenesAsync();
        Assert.Equal(expected, result.Status);
        if (expected == SceneReadStatus.Unsupported) { Assert.Contains("scene.catalog", result.Message); }
        if (expected == SceneReadStatus.Unsupported) { Assert.Contains("Ask an administrator", result.Message); }
    }


    [Fact]
    public async Task ListScenes_ReadsPublicSceneDiscoveryEndpoint()
    {
        var handler = new RecordingHandler(request => request.RequestUri!.AbsolutePath == "/api/scenes"
            ? Json(
                """
                {
                  "scenes": [
                    {
                      "id": "demo-pointcloud",
                      "name": "Demo point cloud",
                      "description": "Synthetic LAS-derived tileset.",
                      "tilesetUrl": "https://server.example/scenes/demo-pointcloud/tileset.json",
                      "bounds": { "west": -122.5, "south": 37.7, "east": -122.4, "north": 37.8 },
                      "capabilities": ["3dtiles", "pointcloud"]
                    }
                  ]
                }
                """)
            : new HttpResponseMessage(HttpStatusCode.NotFound));
        var client = CreateClient(handler);

        var result = await client.ListScenesAsync();

        Assert.True(result.IsOk);
        var scene = Assert.Single(result.Value!.Scenes);
        Assert.Equal("demo-pointcloud", scene.Id);
        Assert.Contains("pointcloud", scene.Capabilities);
    }

    [Fact]
    public async Task IngestPointCloud_PostsMultipartToAdminEndpointAndReturnsTileset()
    {
        HttpRequestMessage? captured = null;
        var handler = new RecordingHandler(request =>
        {
            captured = request;
            if (request.Method == HttpMethod.Post
                && request.RequestUri!.AbsolutePath == "/api/v1/admin/scenes/ingest/pointcloud")
            {
                return new HttpResponseMessage(HttpStatusCode.Created)
                {
                    Content = new StringContent(
                        """
                        {
                          "sceneId": "pc-abc123",
                          "tilesetUrl": "https://server.example/scenes/pc-abc123/tileset.json",
                          "pointCount": 50000,
                          "tileCount": 8,
                          "hasColor": true,
                          "boundingRegionDegrees": [-122.5, 37.7, -122.4, 37.8]
                        }
                        """,
                        Encoding.UTF8,
                        "application/json")
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        var client = CreateClient(handler, adminApiKey: "admin-key");

        var result = await client.IngestPointCloudAsync(new PointCloudIngestRequest
        {
            Content = Encoding.ASCII.GetBytes("LASF-fake-point-cloud"),
            FileName = "survey.las",
            DisplayName = "Survey"
        });

        Assert.True(result.IsOk);
        Assert.Equal("pc-abc123", result.Value!.SceneId);
        Assert.Equal(50000, result.Value.PointCount);
        Assert.True(result.Value.HasColor);
        Assert.NotNull(captured);
        Assert.Equal(HttpMethod.Post, captured!.Method);
        // multipart/form-data carrying the LAS file field.
        Assert.Contains("multipart/form-data", captured.Content!.Headers.ContentType!.MediaType, StringComparison.Ordinal);
        // admin API key forwarded for the admin-authorized ingest endpoint.
        Assert.True(captured.Headers.Contains("X-API-Key"));
    }

    [Fact]
    public async Task IngestPointCloud_MapsPaymentRequiredToEnterpriseGate()
    {
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.PaymentRequired));
        var client = CreateClient(handler);

        var result = await client.IngestPointCloudAsync(new PointCloudIngestRequest
        {
            Content = [1, 2, 3],
            FileName = "survey.las"
        });

        Assert.False(result.IsOk);
        Assert.Equal(SceneReadStatus.PaymentRequired, result.Status);
    }

    [Fact]
    public async Task ResolveTilesetUrl_BuildsSceneServeRoute()
    {
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        var client = CreateClient(handler);

        var url = await client.ResolveTilesetUrlAsync("pc-abc123");

        Assert.Equal("https://server.example/scenes/pc-abc123/tileset.json", url);
    }

    [Fact]
    public async Task ListScenes_WhenNoProfile_ReturnsMissingBinding()
    {
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        var profiles = new InMemoryConsoleEnvironmentProfileStore([], activeProfileId: null);
        var client = new HttpConsoleSceneClient(
            new HttpClient(handler), profiles, new InMemoryConsoleAccountSessionStore());

        var result = await client.ListScenesAsync();

        Assert.False(result.IsOk);
        Assert.Equal(SceneReadStatus.Unavailable, result.Status);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Unsupported_DiscoverAndIngestRenderMissingBinding()
    {
        var client = new UnsupportedConsoleSceneClient();

        var scenes = await client.ListScenesAsync();
        var ingest = await client.IngestPointCloudAsync(new PointCloudIngestRequest { Content = [1], FileName = "a.las" });
        var url = await client.ResolveTilesetUrlAsync("x");

        Assert.Equal(SceneReadStatus.Unavailable, scenes.Status);
        Assert.Equal(SceneReadStatus.Unavailable, ingest.Status);
        Assert.Null(url);
    }

    [Fact]
    public async Task InMemory_IngestAddsDiscoverableScene()
    {
        var client = new InMemoryConsoleSceneClient(scenes: []);

        var ingest = await client.IngestPointCloudAsync(new PointCloudIngestRequest
        {
            Content = Encoding.ASCII.GetBytes("LASF-fake"),
            FileName = "a.las",
            DisplayName = "A"
        });
        var scenes = await client.ListScenesAsync();

        Assert.True(ingest.IsOk);
        Assert.Contains(scenes.Value!.Scenes, s => s.Id == ingest.Value!.SceneId);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, SceneReadStatus.InvalidInput)]
    [InlineData(HttpStatusCode.Unauthorized, SceneReadStatus.Forbidden)]
    [InlineData(HttpStatusCode.Forbidden, SceneReadStatus.Forbidden)]
    [InlineData(HttpStatusCode.PaymentRequired, SceneReadStatus.PaymentRequired)]
    [InlineData(HttpStatusCode.Conflict, SceneReadStatus.Conflict)]
    [InlineData(HttpStatusCode.RequestEntityTooLarge, SceneReadStatus.PayloadTooLarge)]
    [InlineData(HttpStatusCode.UnprocessableEntity, SceneReadStatus.Unprocessable)]
    [InlineData(HttpStatusCode.TooManyRequests, SceneReadStatus.RateLimited)]
    [InlineData(HttpStatusCode.InsufficientStorage, SceneReadStatus.InsufficientStorage)]
    [InlineData(HttpStatusCode.NotFound, SceneReadStatus.Missing)]
    [InlineData(HttpStatusCode.NotImplemented, SceneReadStatus.Unsupported)]
    [InlineData(HttpStatusCode.BadGateway, SceneReadStatus.Unverified)]
    [InlineData(HttpStatusCode.GatewayTimeout, SceneReadStatus.Unverified)]
    public async Task WriteOperations_MapExpectedHttpStatuses(HttpStatusCode code, SceneReadStatus expected)
    {
        var handler = new RecordingHandler(_ => new HttpResponseMessage(code));
        var client = CreateClient(handler);

        var result = await client.IngestArchiveAsync(new SceneArchiveIngestRequest
        {
            Content = [1, 2, 3],
            FileName = "tiles.3tz"
        });

        Assert.Equal(expected, result.Status);
    }

    [Fact]
    public async Task IngestArchiveModelCityGmlAndGenerate_HitExpectedAdminRoutes()
    {
        var paths = new List<string>();
        var handler = new RecordingHandler(request =>
        {
            paths.Add($"{request.Method} {request.RequestUri!.AbsolutePath}");
            var payload = request.RequestUri.AbsolutePath switch
            {
                "/api/v1/admin/scenes/ingest/archive" => """{ "sceneId": "arc-1", "tilesetUrl": "https://server.example/scenes/arc-1/tileset.json", "fileCount": 3, "totalBytes": 12 }""",
                "/api/v1/admin/scenes/ingest/model" => """{ "sceneId": "mdl-1", "tilesetUrl": "https://server.example/scenes/mdl-1/tileset.json", "sourceFormat": "glb", "byteSize": 8 }""",
                "/api/v1/admin/scenes/ingest/citygml" => """{ "sceneId": "bim-1", "tilesetUrl": "https://server.example/scenes/bim-1/tileset.json", "buildingCount": 2, "surfaceCount": 12, "tileCount": 1 }""",
                "/api/v1/admin/scenes/generate" => """{ "sceneId": "gen-1", "intentId": "i-1", "serviceId": "s-1", "tilesetUrl": "https://server.example/scenes/gen-1/tileset.json", "featureCount": 4, "tileCount": 1 }""",
                _ => "{}"
            };
            return new HttpResponseMessage(HttpStatusCode.Created)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            };
        });
        var client = CreateClient(handler);

        var archive = await client.IngestArchiveAsync(new SceneArchiveIngestRequest { Content = [1], FileName = "a.3tz" });
        var model = await client.IngestModelAsync(new SceneModelIngestRequest { Content = [1], FileName = "m.glb", Longitude = -122.4, Latitude = 37.7 });
        var cityGml = await client.IngestCityGmlAsync(new CityGmlIngestRequest { Content = [1], FileName = "b.gml" });
        var generated = await client.GenerateSceneAsync(new GenerateSceneRequest { LayerId = 7, SceneId = "gen-1" });

        Assert.Equal("arc-1", archive.Value!.SceneId);
        Assert.Equal("mdl-1", model.Value!.SceneId);
        Assert.Equal("bim-1", cityGml.Value!.SceneId);
        Assert.Equal("gen-1", generated.Value!.SceneId);
        Assert.Equal(
        [
            "POST /api/v1/admin/scenes/ingest/archive",
            "POST /api/v1/admin/scenes/ingest/model",
            "POST /api/v1/admin/scenes/ingest/citygml",
            "POST /api/v1/admin/scenes/generate"
        ], paths);
    }

    [Fact]
    public async Task GenerateScene_AcceptedResponseReturnsQueuedJob()
    {
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.Accepted)
        {
            Content = new StringContent(
                """{ "jobId": "job-9", "status": "queued", "sourceKind": "feature_layer", "sceneId": "gen-9", "statusUrl": "/api/v1/admin/scenes/jobs/job-9" }""",
                Encoding.UTF8,
                "application/json")
        });
        var client = CreateClient(handler);

        var result = await client.GenerateSceneAsync(new GenerateSceneRequest { LayerId = 5, Async = true });

        Assert.True(result.IsOk);
        Assert.NotNull(result.Value!.AcceptedJob);
        Assert.Equal("job-9", result.Value.AcceptedJob!.JobId);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, SceneReadStatus.Unsupported, SceneReadStatus.Missing)]
    [InlineData(HttpStatusCode.NotImplemented, SceneReadStatus.Unsupported, SceneReadStatus.Unsupported)]
    public async Task SceneJobs_DistinguishMissingJobFromUnsupportedEndpoint(
        HttpStatusCode status,
        SceneReadStatus expectedList,
        SceneReadStatus expectedSingle)
    {
        var handler = new RecordingHandler(_ => new HttpResponseMessage(status));
        var client = CreateClient(handler);

        Assert.Equal(expectedList, (await client.ListJobsAsync()).Status);
        Assert.Equal(expectedSingle, (await client.GetJobAsync("job-1")).Status);
        Assert.Equal(expectedSingle, (await client.CancelJobAsync("job-1")).Status);
    }

    [Fact]
    public async Task DeactivateScene_SendsDeleteToDatasetGuidRoute()
    {
        var datasetId = Guid.NewGuid();
        HttpRequestMessage? captured = null;
        var handler = new RecordingHandler(request =>
        {
            captured = request;
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        });
        var client = CreateClient(handler);

        var result = await client.DeactivateSceneAsync(datasetId);

        Assert.True(result.IsOk);
        Assert.Equal(HttpMethod.Delete, captured!.Method);
        Assert.Equal($"/api/v1/admin/scenes/{datasetId:D}", captured.RequestUri!.AbsolutePath);
    }

    [Fact]
    public async Task ResolveI3sAndGeoVolumesUrls_BuildExpectedRoutes()
    {
        var client = CreateClient(new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));

        Assert.Equal("https://server.example/scenes/pc-1/SceneServer", await client.ResolveI3sUrlAsync("pc-1"));
        Assert.Equal("https://server.example/ogc/geovolumes/collections/pc-1", await client.ResolveGeoVolumesUrlAsync("pc-1"));
    }

    [Fact]
    public async Task UnsupportedAndInMemory_CoverNewMethods()
    {
        var unsupported = new UnsupportedConsoleSceneClient();
        Assert.Equal(SceneReadStatus.Unavailable, (await unsupported.ListDatasetsAsync()).Status);
        Assert.Equal(SceneReadStatus.Unavailable, (await unsupported.IngestArchiveAsync(new() { Content = [1], FileName = "a.zip" })).Status);
        Assert.Equal(SceneReadStatus.Unavailable, (await unsupported.IngestModelAsync(new() { Content = [1], FileName = "m.glb" })).Status);
        Assert.Equal(SceneReadStatus.Unavailable, (await unsupported.IngestCityGmlAsync(new() { Content = [1], FileName = "b.gml" })).Status);
        Assert.Equal(SceneReadStatus.Unavailable, (await unsupported.GenerateSceneAsync(new() { LayerId = 1 })).Status);
        Assert.Equal(SceneReadStatus.Unavailable, (await unsupported.ListJobsAsync()).Status);
        Assert.Equal(SceneReadStatus.Unavailable, (await unsupported.GetJobAsync("j")).Status);
        Assert.Equal(SceneReadStatus.Unavailable, (await unsupported.CancelJobAsync("j")).Status);
        Assert.Equal(SceneReadStatus.Unavailable, (await unsupported.DeactivateSceneAsync(Guid.NewGuid())).Status);
        Assert.Null(await unsupported.ResolveI3sUrlAsync("x"));
        Assert.Null(await unsupported.ResolveGeoVolumesUrlAsync("x"));

        var memory = new InMemoryConsoleSceneClient(scenes: []);
        var gen = await memory.GenerateSceneAsync(new GenerateSceneRequest { LayerId = 1, Async = true });
        Assert.NotNull(gen.Value!.AcceptedJob);
        Assert.Single((await memory.ListJobsAsync()).Value!);
        Assert.True((await memory.CancelJobAsync(gen.Value.AcceptedJob!.JobId)).IsOk);
        var arc = await memory.IngestArchiveAsync(new() { Content = [1, 2], FileName = "a.3tz" });
        var datasets = (await memory.ListDatasetsAsync()).Value!;
        Assert.Contains(datasets, d => d.Id == arc.Value!.SceneId);
        Assert.True((await memory.DeactivateSceneAsync(datasets.Single(d => d.Id == arc.Value!.SceneId).DatasetId)).IsOk);
    }

    private static HttpConsoleSceneClient CreateClient(HttpMessageHandler handler, string? adminApiKey = null)
    {
        var profile = new ConsoleEnvironmentProfile
        {
            Id = "live",
            DisplayName = "Live Server",
            ServerBaseUri = new Uri("https://server.example"),
            UpdatedAt = DateTimeOffset.Parse("2026-06-18T19:00:00Z"),
            Account = new ConsoleAccountBinding
            {
                AuthMode = ConsoleAccountAuthMode.AccountRbac,
                AccountId = "operator.live"
            }
        };
        var profiles = new InMemoryConsoleEnvironmentProfileStore([profile], activeProfileId: profile.Id);
        return new HttpConsoleSceneClient(
            new HttpClient(handler), profiles, new InMemoryConsoleAccountSessionStore(), adminApiKey);
    }

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };

    private sealed class RecordingHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(CloneRequest(request));
            return Task.FromResult(responder(request));
        }

        private static HttpRequestMessage CloneRequest(HttpRequestMessage request)
        {
            var clone = new HttpRequestMessage(request.Method, request.RequestUri);
            foreach (var header in request.Headers)
            {
                clone.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }

            return clone;
        }
    }
}
