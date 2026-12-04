using System.Text.Json.Serialization;

namespace Honua.Console.Contracts;

// The operation status read signs a fresh download link for a completed Export or tile archive on every call.
public sealed record ConsoleOperationDownload
{
    public string? DownloadUrl { get; init; }

    public static string Route(string operationId) => $"{OperateAdminRoutes.Prefix}/operations/{Uri.EscapeDataString(operationId)}";
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ConsoleOperationDownload))]
public sealed partial class ConsoleOperationDownloadJsonContext : JsonSerializerContext;
