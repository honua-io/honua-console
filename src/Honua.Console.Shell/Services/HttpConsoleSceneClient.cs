using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

public sealed class HttpConsoleSceneClient : IConsoleSceneClient
{
    private const string DiscoveryPath = "api/scenes";
    private const string AdminScenesPath = "api/v1/admin/scenes";
    private const string PointCloudIngestPath = "api/v1/admin/scenes/ingest/pointcloud";
    private const string ArchiveIngestPath = "api/v1/admin/scenes/ingest/archive";
    private const string ModelIngestPath = "api/v1/admin/scenes/ingest/model";
    private const string CityGmlIngestPath = "api/v1/admin/scenes/ingest/citygml";
    private const string GeneratePath = "api/v1/admin/scenes/generate";
    private const string JobsPath = "api/v1/admin/scenes/jobs";
    private const string DiscoveryUnsupportedMessage =
        "Scenes are not enabled or available on this server. Ask an administrator to enable scene discovery (scene.catalog).";
    private const string JobsUnsupportedMessage =
        "Async scene jobs are not enabled or available on this server.";

    private readonly HttpClient _http;
    private readonly IConsoleEnvironmentProfileStore _profileStore;
    private readonly IConsoleAccountSessionStore _sessionStore;
    private readonly string? _adminApiKey;

    public HttpConsoleSceneClient(
        HttpClient http,
        IConsoleEnvironmentProfileStore profileStore,
        IConsoleAccountSessionStore sessionStore,
        string? adminApiKey = null)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _profileStore = profileStore ?? throw new ArgumentNullException(nameof(profileStore));
        _sessionStore = sessionStore ?? throw new ArgumentNullException(nameof(sessionStore));
        _adminApiKey = adminApiKey;
    }

    public Task<SceneReadResult<SceneListResponse>> ListScenesAsync(
        CancellationToken cancellationToken = default) =>
        SendReadAsync(
            new ReadSpec<SceneListResponse>
            {
                Path = DiscoveryPath,
                JsonType = SceneJsonContext.Default.SceneListResponse,
                UnsupportedMessage = DiscoveryUnsupportedMessage,
                NotFoundStatus = SceneReadStatus.Unsupported
            },
            cancellationToken);

    public async Task<SceneReadResult<IReadOnlyList<SceneDatasetSummary>>> ListDatasetsAsync(
        CancellationToken cancellationToken = default)
    {
        var result = await SendReadAsync(
                new ReadSpec<SceneDatasetSummary[]>
                {
                    Path = AdminScenesPath,
                    JsonType = SceneJsonContext.Default.SceneDatasetSummaryArray,
                    UnsupportedMessage = "Admin scene dataset listing is not available on this server.",
                    NotFoundStatus = SceneReadStatus.Unsupported
                },
                cancellationToken)
            .ConfigureAwait(false);
        return result.IsOk
            ? SceneReadResult<IReadOnlyList<SceneDatasetSummary>>.Ok(result.Value ?? [])
            : SceneReadResult<IReadOnlyList<SceneDatasetSummary>>.Denied(result.Status, result.Message);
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

        var fields = new List<(string Name, string Value)>();
        AddIfPresent(fields, "displayName", request.DisplayName);
        AddIfPresent(fields, "description", request.Description);
        if (request.SourceCrs is { } crs)
        {
            fields.Add(("sourceEpsg", crs.ToString(CultureInfo.InvariantCulture)));
        }
        fields.Add(("requiresAuth", request.RequiresAuth ? "true" : "false"));

        var upload = new MultipartUpload
        {
            Path = PointCloudIngestPath,
            Content = request.Content,
            FileName = request.FileName,
            Fields = fields
        };
        var spec = new WriteSpec<PointCloudIngestResult>
        {
            JsonType = SceneJsonContext.Default.PointCloudIngestResult,
            IsValid = value => !string.IsNullOrWhiteSpace(value.SceneId),
            FromAcceptedJob = job => new PointCloudIngestResult { SceneId = job.SceneId ?? string.Empty, AcceptedJob = job },
            OperationName = "point-cloud ingest"
        };
        return SendMultipartIngestAsync(upload, spec, cancellationToken);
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

        var fields = new List<(string Name, string Value)>();
        AddCommonFields(fields, new CommonSceneFields { SceneId = request.SceneId, DisplayName = request.DisplayName, Description = request.Description, RequiresAuth = request.RequiresAuth });
        AddIfPresent(fields, "tilesetFileName", request.TilesetFileName);

        var upload = new MultipartUpload
        {
            Path = ArchiveIngestPath,
            Content = request.Content,
            FileName = request.FileName,
            Fields = fields
        };
        var spec = new WriteSpec<SceneArchiveIngestResult>
        {
            JsonType = SceneJsonContext.Default.SceneArchiveIngestResult,
            IsValid = value => !string.IsNullOrWhiteSpace(value.SceneId),
            FromAcceptedJob = job => new SceneArchiveIngestResult { SceneId = job.SceneId ?? string.Empty, AcceptedJob = job },
            OperationName = "archive ingest"
        };
        return SendMultipartIngestAsync(upload, spec, cancellationToken);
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

        var fields = new List<(string Name, string Value)>();
        AddCommonFields(fields, new CommonSceneFields { SceneId = request.SceneId, DisplayName = request.DisplayName, Description = request.Description, RequiresAuth = request.RequiresAuth });
        AddPlacementFields(fields, request);

        var upload = new MultipartUpload
        {
            Path = ModelIngestPath,
            Content = request.Content,
            FileName = request.FileName,
            Fields = fields
        };
        var spec = new WriteSpec<SceneModelIngestResult>
        {
            JsonType = SceneJsonContext.Default.SceneModelIngestResult,
            IsValid = value => !string.IsNullOrWhiteSpace(value.SceneId),
            FromAcceptedJob = job => new SceneModelIngestResult { SceneId = job.SceneId ?? string.Empty, AcceptedJob = job },
            OperationName = "model ingest"
        };
        return SendMultipartIngestAsync(upload, spec, cancellationToken);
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

        var fields = new List<(string Name, string Value)>();
        AddCommonFields(fields, new CommonSceneFields { SceneId = request.SceneId, DisplayName = request.DisplayName, Description = request.Description, RequiresAuth = request.RequiresAuth });

        var upload = new MultipartUpload
        {
            Path = CityGmlIngestPath,
            Content = request.Content,
            FileName = request.FileName,
            Fields = fields
        };
        var spec = new WriteSpec<CityGmlIngestResult>
        {
            JsonType = SceneJsonContext.Default.CityGmlIngestResult,
            IsValid = value => !string.IsNullOrWhiteSpace(value.SceneId),
            FromAcceptedJob = job => new CityGmlIngestResult { SceneId = job.SceneId ?? string.Empty, AcceptedJob = job },
            OperationName = "CityGML ingest"
        };
        return SendMultipartIngestAsync(upload, spec, cancellationToken);
    }

    public async Task<SceneReadResult<GenerateSceneResult>> GenerateSceneAsync(
        GenerateSceneRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.LayerId <= 0)
        {
            return SceneReadResult<GenerateSceneResult>.Denied(
                SceneReadStatus.InvalidInput, "Enter a positive layer ID to generate a 3D scene.");
        }

        var json = JsonSerializer.Serialize(request, SceneJsonContext.Default.GenerateSceneRequest);
        using var body = new StringContent(json, Encoding.UTF8, "application/json");
        var spec = new WriteSpec<GenerateSceneResult>
        {
            JsonType = SceneJsonContext.Default.GenerateSceneResult,
            IsValid = value => !string.IsNullOrWhiteSpace(value.SceneId),
            FromAcceptedJob = job => new GenerateSceneResult { SceneId = job.SceneId ?? string.Empty, AcceptedJob = job },
            OperationName = "scene generation"
        };
        return await SendWriteAsync(new WriteRequest<GenerateSceneResult>(GeneratePath, body, spec), cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<SceneReadResult<IReadOnlyList<SceneJobStatusResult>>> ListJobsAsync(
        CancellationToken cancellationToken = default)
    {
        var result = await SendReadAsync(
                new ReadSpec<SceneJobStatusResult[]>
                {
                    Path = JobsPath,
                    JsonType = SceneJsonContext.Default.SceneJobStatusResultArray,
                    UnsupportedMessage = JobsUnsupportedMessage,
                    NotFoundStatus = SceneReadStatus.Unsupported
                },
                cancellationToken)
            .ConfigureAwait(false);
        return result.IsOk
            ? SceneReadResult<IReadOnlyList<SceneJobStatusResult>>.Ok(result.Value ?? [])
            : SceneReadResult<IReadOnlyList<SceneJobStatusResult>>.Denied(result.Status, result.Message);
    }

    public Task<SceneReadResult<SceneJobStatusResult>> GetJobAsync(
        string jobId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(jobId))
        {
            return Task.FromResult(SceneReadResult<SceneJobStatusResult>.Denied(
                SceneReadStatus.InvalidInput, "A job ID is required."));
        }

        return SendReadAsync(
            new ReadSpec<SceneJobStatusResult>
            {
                Path = $"{JobsPath}/{Uri.EscapeDataString(jobId)}",
                JsonType = SceneJsonContext.Default.SceneJobStatusResult,
                UnsupportedMessage = JobsUnsupportedMessage,
                NotFoundStatus = SceneReadStatus.Missing
            },
            cancellationToken);
    }

    public Task<SceneReadResult<bool>> CancelJobAsync(
        string jobId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(jobId))
        {
            return Task.FromResult(SceneReadResult<bool>.Denied(
                SceneReadStatus.InvalidInput, "A job ID is required."));
        }

        return SendDeleteAsync(
            new DeleteTarget($"{JobsPath}/{Uri.EscapeDataString(jobId)}", new FailureContext("scene job cancellation", SceneReadStatus.Missing)),
            cancellationToken);
    }

    public Task<SceneReadResult<bool>> DeactivateSceneAsync(
        Guid datasetId,
        CancellationToken cancellationToken = default)
    {
        if (datasetId == Guid.Empty)
        {
            return Task.FromResult(SceneReadResult<bool>.Denied(
                SceneReadStatus.InvalidInput, "A valid scene dataset ID is required."));
        }

        return SendDeleteAsync(
            new DeleteTarget($"{AdminScenesPath}/{datasetId:D}", new FailureContext("scene deactivation", SceneReadStatus.Missing)),
            cancellationToken);
    }

    public Task<string?> ResolveTilesetUrlAsync(
        string sceneId,
        CancellationToken cancellationToken = default) =>
        ResolveSceneRouteAsync(sceneId, "scenes/{0}/tileset.json", cancellationToken);

    public Task<string?> ResolveI3sUrlAsync(
        string sceneId,
        CancellationToken cancellationToken = default) =>
        ResolveSceneRouteAsync(sceneId, "scenes/{0}/SceneServer", cancellationToken);

    public Task<string?> ResolveGeoVolumesUrlAsync(
        string sceneId,
        CancellationToken cancellationToken = default) =>
        ResolveSceneRouteAsync(sceneId, "ogc/geovolumes/collections/{0}", cancellationToken);

    private async Task<string?> ResolveSceneRouteAsync(
        string sceneId,
        string routeFormat,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(sceneId))
        {
            return null;
        }

        var profile = await _profileStore.GetActiveProfileAsync(cancellationToken).ConfigureAwait(false);
        if (profile is null)
        {
            return null;
        }

        var path = string.Format(CultureInfo.InvariantCulture, routeFormat, Uri.EscapeDataString(sceneId));
        return BuildUri(profile.ServerBaseUri, path).AbsoluteUri;
    }

    private async Task<SceneReadResult<T>> SendReadAsync<T>(
        ReadSpec<T> spec,
        CancellationToken cancellationToken)
    {
        var profile = await _profileStore.GetActiveProfileAsync(cancellationToken).ConfigureAwait(false);
        if (profile is null)
        {
            return SceneReadResult<T>.Denied(SceneReadStatus.Unavailable, ScenePresentation.MissingBindingMessage);
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, BuildUri(profile.ServerBaseUri, spec.Path));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        await ApplyAuthAsync(request, profile, cancellationToken).ConfigureAwait(false);

        try
        {
            using var response = await _http
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                return DescribeReadFailure(response, spec);
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            var value = await JsonSerializer.DeserializeAsync(stream, spec.JsonType, cancellationToken).ConfigureAwait(false);
            return value is null
                ? SceneReadResult<T>.Denied(SceneReadStatus.Unavailable, "The honua-server scene API returned an empty response.")
                : SceneReadResult<T>.Ok(value);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or JsonException)
        {
            return SceneReadResult<T>.Denied(
                SceneReadStatus.Unavailable,
                "The honua-server scene API is unreachable or returned an unreadable response.");
        }
    }

    private static SceneReadResult<T> DescribeReadFailure<T>(HttpResponseMessage response, ReadSpec<T> spec)
    {
        if (response.StatusCode == HttpStatusCode.NotImplemented)
        {
            return SceneReadResult<T>.Denied(SceneReadStatus.Unsupported, spec.UnsupportedMessage);
        }
        if (response.StatusCode == HttpStatusCode.NotFound && spec.NotFoundStatus == SceneReadStatus.Unsupported)
        {
            return SceneReadResult<T>.Denied(SceneReadStatus.Unsupported, spec.UnsupportedMessage);
        }

        return SceneReadResult<T>.Denied(
            MapStatus(response.StatusCode),
            $"The honua-server scene API returned {(int)response.StatusCode} {response.ReasonPhrase}.");
    }

    private async Task<SceneReadResult<T>> SendMultipartIngestAsync<T>(
        MultipartUpload upload,
        WriteSpec<T> spec,
        CancellationToken cancellationToken)
    {
        using var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(upload.Content);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(fileContent, "file", upload.FileName);
        foreach (var (name, value) in upload.Fields)
        {
            form.Add(new StringContent(value), name);
        }

        return await SendWriteAsync(new WriteRequest<T>(upload.Path, form, spec), cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<SceneReadResult<T>> SendWriteAsync<T>(
        WriteRequest<T> write,
        CancellationToken cancellationToken)
    {
        var profile = await _profileStore.GetActiveProfileAsync(cancellationToken).ConfigureAwait(false);
        if (profile is null)
        {
            return SceneReadResult<T>.Denied(SceneReadStatus.Unavailable, ScenePresentation.MissingBindingMessage);
        }

        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, BuildUri(profile.ServerBaseUri, write.Path))
        {
            Content = write.Body
        };
        httpRequest.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        await ApplyAuthAsync(httpRequest, profile, cancellationToken).ConfigureAwait(false);

        try
        {
            using var response = await _http
                .SendAsync(httpRequest, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                var failure = new FailureContext(write.Spec.OperationName, SceneReadStatus.Missing);
                return await DescribeWriteFailureAsync<T>(response, failure, cancellationToken).ConfigureAwait(false);
            }

            return await ReadWriteResponseAsync(response, write.Spec, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (HttpRequestException failure) when (ConsoleWriteOutcome.IsNotSent(httpRequest))
        {
            return SceneReadResult<T>.Denied(SceneReadStatus.Unavailable, ConsoleWriteOutcome.NotSentDetail(failure));
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or JsonException)
        {
            return Unverified<T>();
        }
    }

    private static async Task<SceneReadResult<T>> ReadWriteResponseAsync<T>(
        HttpResponseMessage response,
        WriteSpec<T> spec,
        CancellationToken cancellationToken)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Accepted)
        {
            var job = await JsonSerializer
                .DeserializeAsync(stream, SceneJsonContext.Default.SceneJobAcceptedResult, cancellationToken)
                .ConfigureAwait(false);
            return string.IsNullOrWhiteSpace(job?.JobId)
                ? Unverified<T>()
                : SceneReadResult<T>.Ok(spec.FromAcceptedJob(job));
        }

        var value = await JsonSerializer.DeserializeAsync(stream, spec.JsonType, cancellationToken).ConfigureAwait(false);
        return value is null || !spec.IsValid(value)
            ? Unverified<T>()
            : SceneReadResult<T>.Ok(value);
    }

    private async Task<SceneReadResult<bool>> SendDeleteAsync(
        DeleteTarget target,
        CancellationToken cancellationToken)
    {
        var profile = await _profileStore.GetActiveProfileAsync(cancellationToken).ConfigureAwait(false);
        if (profile is null)
        {
            return SceneReadResult<bool>.Denied(SceneReadStatus.Unavailable, ScenePresentation.MissingBindingMessage);
        }

        using var httpRequest = new HttpRequestMessage(HttpMethod.Delete, BuildUri(profile.ServerBaseUri, target.Path));
        httpRequest.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        await ApplyAuthAsync(httpRequest, profile, cancellationToken).ConfigureAwait(false);

        try
        {
            using var response = await _http
                .SendAsync(httpRequest, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);

            if (response.IsSuccessStatusCode)
            {
                return SceneReadResult<bool>.Ok(true);
            }

            return await DescribeWriteFailureAsync<bool>(response, target.Failure, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (HttpRequestException failure) when (ConsoleWriteOutcome.IsNotSent(httpRequest))
        {
            return SceneReadResult<bool>.Denied(SceneReadStatus.Unavailable, ConsoleWriteOutcome.NotSentDetail(failure));
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or JsonException)
        {
            return Unverified<bool>();
        }
    }

    private static async Task<SceneReadResult<T>> DescribeWriteFailureAsync<T>(
        HttpResponseMessage response,
        FailureContext failure,
        CancellationToken cancellationToken)
    {
        if (response.StatusCode is HttpStatusCode.BadGateway or HttpStatusCode.GatewayTimeout)
        {
            return Unverified<T>();
        }

        var fallback = response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.NotImplemented
            && failure.NotFoundStatus == SceneReadStatus.Unsupported
            ? JobsUnsupportedMessage
            : $"The {failure.OperationName} endpoint returned {(int)response.StatusCode} {response.ReasonPhrase}.";
        var problem = await ConsoleServerHttp.ReadProblemAsync(response, fallback, cancellationToken).ConfigureAwait(false);
        var mapped = response.StatusCode == HttpStatusCode.NotFound ? failure.NotFoundStatus : MapStatus(response.StatusCode);
        return SceneReadResult<T>.Denied(mapped, problem.Message);
    }

    private static SceneReadResult<T> Unverified<T>() =>
        SceneReadResult<T>.Denied(SceneReadStatus.Unverified, ConsoleWriteOutcome.UnverifiedDetail);

    private static void AddCommonFields(List<(string Name, string Value)> fields, CommonSceneFields common)
    {
        AddIfPresent(fields, "sceneId", common.SceneId);
        AddIfPresent(fields, "displayName", common.DisplayName);
        AddIfPresent(fields, "description", common.Description);
        fields.Add(("requiresAuth", common.RequiresAuth ? "true" : "false"));
    }

    private static void AddPlacementFields(List<(string Name, string Value)> fields, SceneModelIngestRequest request)
    {
        fields.Add(("longitude", request.Longitude.ToString(CultureInfo.InvariantCulture)));
        fields.Add(("latitude", request.Latitude.ToString(CultureInfo.InvariantCulture)));
        fields.Add(("height", request.Height.ToString(CultureInfo.InvariantCulture)));
        fields.Add(("headingDegrees", request.HeadingDegrees.ToString(CultureInfo.InvariantCulture)));
        fields.Add(("pitchDegrees", request.PitchDegrees.ToString(CultureInfo.InvariantCulture)));
        fields.Add(("rollDegrees", request.RollDegrees.ToString(CultureInfo.InvariantCulture)));
        fields.Add(("scale", request.Scale.ToString(CultureInfo.InvariantCulture)));
    }

    private static void AddIfPresent(List<(string Name, string Value)> fields, string name, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            fields.Add((name, value));
        }
    }

    private async Task ApplyAuthAsync(
        HttpRequestMessage request,
        ConsoleEnvironmentProfile profile,
        CancellationToken cancellationToken)
    {
        var token = await ConsoleServerHttp.ResolveForwardableBearerAsync(_sessionStore, profile, cancellationToken)
            .ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(token))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }
        else if (!string.IsNullOrWhiteSpace(_adminApiKey))
        {
            request.Headers.TryAddWithoutValidation("X-API-Key", _adminApiKey);
        }
    }

    private static Uri BuildUri(Uri baseUri, string relativePath) =>
        ConsoleServerHttp.BuildUri(baseUri, relativePath);

    private static SceneReadStatus MapStatus(HttpStatusCode code) => code switch
    {
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => SceneReadStatus.Forbidden,
        HttpStatusCode.PaymentRequired => SceneReadStatus.PaymentRequired,
        HttpStatusCode.Conflict => SceneReadStatus.Conflict,
        HttpStatusCode.BadRequest => SceneReadStatus.InvalidInput,
        HttpStatusCode.RequestEntityTooLarge => SceneReadStatus.PayloadTooLarge,
        HttpStatusCode.UnprocessableEntity => SceneReadStatus.Unprocessable,
        HttpStatusCode.TooManyRequests => SceneReadStatus.RateLimited,
        HttpStatusCode.InsufficientStorage => SceneReadStatus.InsufficientStorage,
        HttpStatusCode.NotFound => SceneReadStatus.Missing,
        HttpStatusCode.NotImplemented => SceneReadStatus.Unsupported,
        _ => SceneReadStatus.Unavailable
    };

    private sealed class ReadSpec<T>
    {
        public required string Path { get; init; }
        public required JsonTypeInfo<T> JsonType { get; init; }
        public required string UnsupportedMessage { get; init; }
        public required SceneReadStatus NotFoundStatus { get; init; }
    }

    private sealed class MultipartUpload
    {
        public required string Path { get; init; }
        public required byte[] Content { get; init; }
        public required string FileName { get; init; }
        public required IReadOnlyList<(string Name, string Value)> Fields { get; init; }
    }

    private sealed class WriteSpec<T>
    {
        public required JsonTypeInfo<T> JsonType { get; init; }
        public required Func<T, bool> IsValid { get; init; }
        public required Func<SceneJobAcceptedResult, T> FromAcceptedJob { get; init; }
        public required string OperationName { get; init; }
    }

    private sealed record WriteRequest<T>(string Path, HttpContent Body, WriteSpec<T> Spec);

    private readonly record struct FailureContext(string OperationName, SceneReadStatus NotFoundStatus);

    private sealed record DeleteTarget(string Path, FailureContext Failure);

    private sealed class CommonSceneFields
    {
        public string? SceneId { get; init; }
        public string? DisplayName { get; init; }
        public string? Description { get; init; }
        public bool RequiresAuth { get; init; }
    }
}
