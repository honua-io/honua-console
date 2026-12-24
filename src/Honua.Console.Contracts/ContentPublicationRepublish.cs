using System.Text.Json;
using System.Text.Json.Serialization;

namespace Honua.Console.Contracts;

// A republish drops whatever it leaves out, so members the Console does not model are sent back as they were read.
public abstract record HonuaContentPublicationContract
{
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? UnknownMembers { get; init; }
}

public sealed partial record HonuaContentPublicationVersion
{
    [JsonPropertyName("sourceMetadataRevision")]
    public long? SourceMetadataRevision { get; init; }

    [JsonPropertyName("sourceMetadataEtag")]
    public string? SourceMetadataEtag { get; init; }

    [JsonPropertyName("appManifestId")]
    public string? AppManifestId { get; init; }

    [JsonPropertyName("appBundleArtifactId")]
    public string? AppBundleArtifactId { get; init; }

    [JsonPropertyName("jobId")]
    public string? JobId { get; init; }

    [JsonPropertyName("operationId")]
    public string? OperationId { get; init; }

    [JsonPropertyName("correlationId")]
    public string? CorrelationId { get; init; }

    [JsonPropertyName("auditRef")]
    public string? AuditRef { get; init; }
}

public sealed partial record HonuaRepublishContentRequest
{
    [JsonPropertyName("sourceMetadataRevision")]
    public long? SourceMetadataRevision { get; init; }

    [JsonPropertyName("sourceMetadataEtag")]
    public string? SourceMetadataEtag { get; init; }

    [JsonPropertyName("appManifestId")]
    public string? AppManifestId { get; init; }

    [JsonPropertyName("appBundleArtifactId")]
    public string? AppBundleArtifactId { get; init; }

    // JobId, OperationId, CorrelationId and AuditRef stay behind: they name the run that published the earlier version.
    public static HonuaRepublishContentRequest KeepingEverythingFrom(HonuaContentPublicationVersion version)
    {
        ArgumentNullException.ThrowIfNull(version);

        return new()
        {
            Title = version.Title,
            SourceContentId = version.SourceContentId,
            SourcePackageId = version.SourcePackageId,
            ContentHash = version.ContentHash,
            ContentVersionId = version.ContentVersionId,
            SourceMetadataRevision = version.SourceMetadataRevision,
            SourceMetadataEtag = version.SourceMetadataEtag,
            AppManifestId = version.AppManifestId,
            AppBundleArtifactId = version.AppBundleArtifactId,
            DefaultViewBbox = version.DefaultViewBbox,
            Dependencies = version.Dependencies,
            Provenance = version.Provenance,
            UnknownMembers = version.UnknownMembers
        };
    }
}
