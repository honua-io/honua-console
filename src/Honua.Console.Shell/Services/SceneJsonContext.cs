using System.Text.Json.Serialization;
using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

[JsonSourceGenerationOptions(
    PropertyNameCaseInsensitive = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(SceneListResponse))]
[JsonSerializable(typeof(SceneSummary))]
[JsonSerializable(typeof(SceneDatasetSummary[]))]
[JsonSerializable(typeof(PointCloudIngestResult))]
[JsonSerializable(typeof(SceneArchiveIngestResult))]
[JsonSerializable(typeof(SceneModelIngestResult))]
[JsonSerializable(typeof(CityGmlIngestResult))]
[JsonSerializable(typeof(GenerateSceneRequest))]
[JsonSerializable(typeof(GenerateSceneResult))]
[JsonSerializable(typeof(SceneJobAcceptedResult))]
[JsonSerializable(typeof(SceneJobStatusResult))]
[JsonSerializable(typeof(SceneJobStatusResult[]))]
internal sealed partial class SceneJsonContext : JsonSerializerContext
{
}
