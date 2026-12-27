using System.Text.Json.Serialization;
using Honua.Console.Contracts;

namespace Honua.Console.Shell.Models;

public sealed record SceneBounds
{
    [JsonPropertyName("west")]
    public double West { get; init; }

    [JsonPropertyName("south")]
    public double South { get; init; }

    [JsonPropertyName("east")]
    public double East { get; init; }

    [JsonPropertyName("north")]
    public double North { get; init; }
}

public sealed record SceneSummary
{
    [JsonPropertyName("id")]
    public string Id { get; init; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; init; } = string.Empty;

    [JsonPropertyName("description")]
    public string? Description { get; init; }

    [JsonPropertyName("servingFormat")]
    public string? ServingFormat { get; init; }

    [JsonPropertyName("contentKind")]
    public string? ContentKind { get; init; }

    [JsonPropertyName("tilesetUrl")]
    public string? TilesetUrl { get; init; }

    [JsonPropertyName("bounds")]
    public SceneBounds? Bounds { get; init; }

    [JsonPropertyName("capabilities")]
    public IReadOnlyList<string> Capabilities { get; init; } = [];

    [JsonPropertyName("attribution")]
    public IReadOnlyList<string> Attribution { get; init; } = [];

    [JsonPropertyName("updatedAt")]
    public DateTimeOffset? UpdatedAt { get; init; }
}

public sealed record SceneListResponse
{
    [JsonRequired]
    [JsonPropertyName("scenes")]
    public IReadOnlyList<SceneSummary> Scenes { get; init; } = [];
}

public sealed record SceneDatasetSummary
{
    [JsonPropertyName("datasetId")]
    public Guid DatasetId { get; init; }

    [JsonPropertyName("id")]
    public string Id { get; init; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; init; } = string.Empty;

    [JsonPropertyName("description")]
    public string? Description { get; init; }

    [JsonPropertyName("datasetType")]
    public string DatasetType { get; init; } = "hosted_tiles";

    [JsonPropertyName("servingFormat")]
    public string ServingFormat { get; init; } = "3d-tiles";

    [JsonPropertyName("contentKind")]
    public string ContentKind { get; init; } = "unclassified";

    [JsonPropertyName("isPublic")]
    public bool IsPublic { get; init; }

    [JsonPropertyName("requiresAuth")]
    public bool RequiresAuth { get; init; }

    [JsonPropertyName("status")]
    public string Status { get; init; } = "active";

    [JsonPropertyName("revision")]
    public int Revision { get; init; }

    [JsonPropertyName("createdAt")]
    public DateTimeOffset CreatedAt { get; init; }

    [JsonPropertyName("updatedAt")]
    public DateTimeOffset? UpdatedAt { get; init; }
}

public sealed record SceneJobAcceptedResult
{
    [JsonPropertyName("jobId")]
    public string JobId { get; init; } = string.Empty;

    [JsonPropertyName("status")]
    public string Status { get; init; } = string.Empty;

    [JsonPropertyName("sourceKind")]
    public string SourceKind { get; init; } = string.Empty;

    [JsonPropertyName("sceneId")]
    public string? SceneId { get; init; }

    [JsonPropertyName("statusUrl")]
    public string StatusUrl { get; init; } = string.Empty;

    [JsonPropertyName("createdAt")]
    public DateTimeOffset CreatedAt { get; init; }
}

public sealed record SceneJobStatusResult
{
    [JsonPropertyName("jobId")]
    public string JobId { get; init; } = string.Empty;

    [JsonPropertyName("sourceKind")]
    public string SourceKind { get; init; } = string.Empty;

    [JsonPropertyName("status")]
    public string Status { get; init; } = string.Empty;

    [JsonPropertyName("sceneId")]
    public string? SceneId { get; init; }

    [JsonPropertyName("statusUrl")]
    public string StatusUrl { get; init; } = string.Empty;

    [JsonPropertyName("tilesetUrl")]
    public string? TilesetUrl { get; init; }

    [JsonPropertyName("i3sUrl")]
    public string? I3sUrl { get; init; }

    [JsonPropertyName("tileCount")]
    public int? TileCount { get; init; }

    [JsonPropertyName("fileCount")]
    public int? FileCount { get; init; }

    [JsonPropertyName("byteSize")]
    public long? ByteSize { get; init; }

    [JsonPropertyName("warnings")]
    public IReadOnlyList<string> Warnings { get; init; } = [];

    [JsonPropertyName("errorCode")]
    public string? ErrorCode { get; init; }

    [JsonPropertyName("errorMessage")]
    public string? ErrorMessage { get; init; }

    [JsonPropertyName("createdAt")]
    public DateTimeOffset CreatedAt { get; init; }

    [JsonPropertyName("startedAt")]
    public DateTimeOffset? StartedAt { get; init; }

    [JsonPropertyName("completedAt")]
    public DateTimeOffset? CompletedAt { get; init; }

    public bool IsActive =>
        string.Equals(Status, "queued", StringComparison.OrdinalIgnoreCase)
        || string.Equals(Status, "running", StringComparison.OrdinalIgnoreCase);
}

public sealed record PointCloudIngestResult
{
    [JsonPropertyName("sceneId")]
    public string SceneId { get; init; } = string.Empty;

    [JsonPropertyName("tilesetUrl")]
    public string TilesetUrl { get; init; } = string.Empty;

    [JsonPropertyName("pointCount")]
    public int PointCount { get; init; }

    [JsonPropertyName("tileCount")]
    public int TileCount { get; init; }

    [JsonPropertyName("hasColor")]
    public bool HasColor { get; init; }

    [JsonPropertyName("boundingRegionDegrees")]
    public IReadOnlyList<double> BoundingRegionDegrees { get; init; } = [];

    [JsonIgnore]
    public SceneJobAcceptedResult? AcceptedJob { get; init; }
}

public sealed record SceneArchiveIngestResult
{
    [JsonPropertyName("sceneId")]
    public string SceneId { get; init; } = string.Empty;

    [JsonPropertyName("tilesetUrl")]
    public string TilesetUrl { get; init; } = string.Empty;

    [JsonPropertyName("i3sUrl")]
    public string I3sUrl { get; init; } = string.Empty;

    [JsonPropertyName("tilesetFileName")]
    public string TilesetFileName { get; init; } = "tileset.json";

    [JsonPropertyName("tilesetVersion")]
    public string TilesetVersion { get; init; } = "1.1";

    [JsonPropertyName("fileCount")]
    public int FileCount { get; init; }

    [JsonPropertyName("totalBytes")]
    public long TotalBytes { get; init; }

    [JsonPropertyName("warnings")]
    public IReadOnlyList<string> Warnings { get; init; } = [];

    [JsonIgnore]
    public SceneJobAcceptedResult? AcceptedJob { get; init; }
}

public sealed record SceneModelIngestResult
{
    [JsonPropertyName("sceneId")]
    public string SceneId { get; init; } = string.Empty;

    [JsonPropertyName("tilesetUrl")]
    public string TilesetUrl { get; init; } = string.Empty;

    [JsonPropertyName("i3sUrl")]
    public string I3sUrl { get; init; } = string.Empty;

    [JsonPropertyName("sourceFormat")]
    public string SourceFormat { get; init; } = string.Empty;

    [JsonPropertyName("byteSize")]
    public long ByteSize { get; init; }

    [JsonPropertyName("boundingRegionDegrees")]
    public IReadOnlyList<double> BoundingRegionDegrees { get; init; } = [];

    [JsonPropertyName("minHeightMeters")]
    public double MinHeightMeters { get; init; }

    [JsonPropertyName("maxHeightMeters")]
    public double MaxHeightMeters { get; init; }

    [JsonPropertyName("warnings")]
    public IReadOnlyList<string> Warnings { get; init; } = [];

    [JsonIgnore]
    public SceneJobAcceptedResult? AcceptedJob { get; init; }
}

public sealed record CityGmlIngestResult
{
    [JsonPropertyName("sceneId")]
    public string SceneId { get; init; } = string.Empty;

    [JsonPropertyName("tilesetUrl")]
    public string TilesetUrl { get; init; } = string.Empty;

    [JsonPropertyName("buildingCount")]
    public int BuildingCount { get; init; }

    [JsonPropertyName("surfaceCount")]
    public int SurfaceCount { get; init; }

    [JsonPropertyName("tileCount")]
    public int TileCount { get; init; }

    [JsonPropertyName("disciplines")]
    public IReadOnlyList<string> Disciplines { get; init; } = [];

    [JsonPropertyName("boundingRegionDegrees")]
    public IReadOnlyList<double> BoundingRegionDegrees { get; init; } = [];

    [JsonPropertyName("warnings")]
    public IReadOnlyList<string> Warnings { get; init; } = [];

    [JsonIgnore]
    public SceneJobAcceptedResult? AcceptedJob { get; init; }
}

public sealed record GenerateSceneRequest
{
    [JsonPropertyName("layerId")]
    public required int LayerId { get; init; }

    [JsonPropertyName("sceneId")]
    public string? SceneId { get; init; }

    [JsonPropertyName("displayName")]
    public string? DisplayName { get; init; }

    [JsonPropertyName("description")]
    public string? Description { get; init; }

    [JsonPropertyName("maxFeatureCount")]
    public int? MaxFeatureCount { get; init; }

    [JsonPropertyName("verticalUnit")]
    public string? VerticalUnit { get; init; }

    [JsonPropertyName("async")]
    public bool Async { get; init; }
}

public sealed record GenerateSceneResult
{
    [JsonPropertyName("sceneId")]
    public string SceneId { get; init; } = string.Empty;

    [JsonPropertyName("intentId")]
    public string IntentId { get; init; } = string.Empty;

    [JsonPropertyName("serviceId")]
    public string ServiceId { get; init; } = string.Empty;

    [JsonPropertyName("tilesetUrl")]
    public string TilesetUrl { get; init; } = string.Empty;

    [JsonPropertyName("featureCount")]
    public int FeatureCount { get; init; }

    [JsonPropertyName("tileCount")]
    public int TileCount { get; init; }

    [JsonPropertyName("boundingRegionDegrees")]
    public IReadOnlyList<double> BoundingRegionDegrees { get; init; } = [];

    [JsonPropertyName("geometricError")]
    public double GeometricError { get; init; }

    [JsonPropertyName("warnings")]
    public IReadOnlyList<string> Warnings { get; init; } = [];

    [JsonIgnore]
    public SceneJobAcceptedResult? AcceptedJob { get; init; }
}

public enum SceneReadStatus
{
    Ok,
    Missing,
    Forbidden,
    Unsupported,
    PaymentRequired,
    Conflict,
    InvalidInput,
    PayloadTooLarge,
    Unprocessable,
    RateLimited,
    InsufficientStorage,
    Unavailable,
    Unverified
}

public sealed record SceneReadResult<T>
{
    public SceneReadStatus Status { get; init; }

    public T? Value { get; init; }

    public string Message { get; init; } = string.Empty;

    public bool IsOk => Status == SceneReadStatus.Ok;

    public static SceneReadResult<T> Ok(T value) =>
        new() { Status = SceneReadStatus.Ok, Value = value };

    public static SceneReadResult<T> Denied(SceneReadStatus status, string message) =>
        new() { Status = status, Message = message };
}

public sealed record PointCloudIngestRequest
{
    public required byte[] Content { get; init; }

    public required string FileName { get; init; }

    public string? DisplayName { get; init; }

    public string? Description { get; init; }

    public int? SourceCrs { get; init; }

    public bool RequiresAuth { get; init; } = true;
}

public sealed record SceneArchiveIngestRequest
{
    public required byte[] Content { get; init; }

    public required string FileName { get; init; }

    public string? SceneId { get; init; }

    public string? DisplayName { get; init; }

    public string? Description { get; init; }

    public string? TilesetFileName { get; init; }

    public bool RequiresAuth { get; init; } = true;
}

public sealed record SceneModelIngestRequest
{
    public required byte[] Content { get; init; }

    public required string FileName { get; init; }

    public double Longitude { get; init; }

    public double Latitude { get; init; }

    public double Height { get; init; }

    public double HeadingDegrees { get; init; }

    public double PitchDegrees { get; init; }

    public double RollDegrees { get; init; }

    public double Scale { get; init; } = 1.0;

    public string? SceneId { get; init; }

    public string? DisplayName { get; init; }

    public string? Description { get; init; }

    public bool RequiresAuth { get; init; } = true;
}

public sealed record CityGmlIngestRequest
{
    public required byte[] Content { get; init; }

    public required string FileName { get; init; }

    public string? SceneId { get; init; }

    public string? DisplayName { get; init; }

    public string? Description { get; init; }

    public bool RequiresAuth { get; init; } = true;
}

public static class ScenePresentation
{
    public const string MissingBindingMessage =
        "Connect a honua-server environment (Honua:Server:BaseUrl) to discover and view 3D scenes.";

    public static string Title(SceneReadStatus status) => status switch
    {
        SceneReadStatus.Missing => "Not found",
        SceneReadStatus.Forbidden => "Permission required",
        SceneReadStatus.Unsupported => "Unsupported by this server",
        SceneReadStatus.PaymentRequired => "Enterprise feature",
        SceneReadStatus.Conflict => "Conflict",
        SceneReadStatus.InvalidInput => "Invalid input",
        SceneReadStatus.PayloadTooLarge => "File too large",
        SceneReadStatus.Unprocessable => "Unprocessable content",
        SceneReadStatus.RateLimited => "Rate limited",
        SceneReadStatus.InsufficientStorage => "Storage full",
        SceneReadStatus.Unverified => ConsoleWriteOutcome.UnverifiedState,
        _ => "Temporarily unavailable"
    };

    public static string FallbackMessage(SceneReadStatus status) => status switch
    {
        SceneReadStatus.Missing => "The requested scene was not found on this server build.",
        SceneReadStatus.Forbidden => "The active environment profile is not permitted to access scenes.",
        SceneReadStatus.Unsupported => "The connected server does not advertise this scene operation.",
        SceneReadStatus.PaymentRequired => "This scene feature requires an Enterprise edition entitlement on the connected server.",
        SceneReadStatus.Conflict => "A scene with this identifier already exists on the server.",
        SceneReadStatus.InvalidInput => "The scene request was rejected by the server.",
        SceneReadStatus.PayloadTooLarge => "The uploaded file exceeds the server size limit.",
        SceneReadStatus.Unprocessable => "The server could not process the uploaded scene data.",
        SceneReadStatus.RateLimited => "Too many scene requests were sent. Wait briefly and retry.",
        SceneReadStatus.InsufficientStorage => "The server does not have enough free storage for this scene.",
        _ => "The honua-server scene API could not be reached. Retry once the environment is connected."
    };
}
