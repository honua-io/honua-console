using System.Text.Json.Serialization;

namespace Honua.Console.Contracts;

public sealed record HonuaContentPublicationVersionDocument
{
    [JsonPropertyName("publicationId")]
    public string PublicationId { get; init; } = string.Empty;

    [JsonPropertyName("versionId")]
    public string VersionId { get; init; } = string.Empty;

    [JsonPropertyName("contentPayload")]
    public string? ContentPayload { get; init; }
}

public partial interface IHonuaContentPublicationClient
{
    // Any platform administrator can read this, unlike the published route, which applies the publication's own policy.
    Task<HonuaAdminEndpointResult<HonuaContentPublicationVersionDocument>> GetVersionDocumentAsync(
        string publicationId,
        string versionSelector,
        CancellationToken cancellationToken = default);
}

public sealed partial class HonuaContentPublicationHttpClient
{
    public Task<HonuaAdminEndpointResult<HonuaContentPublicationVersionDocument>> GetVersionDocumentAsync(
        string publicationId,
        string versionSelector,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(publicationId);
        ArgumentException.ThrowIfNullOrWhiteSpace(versionSelector);

        return SendAsync<HonuaContentPublicationVersionDocument>(
            () => new HttpRequestMessage(HttpMethod.Get, $"{Base}/{Uri.EscapeDataString(publicationId)}/versions/{Uri.EscapeDataString(versionSelector)}/document"),
            "GET /api/v1/console/publications/{publicationId}/versions/{versionSelector}/document",
            cancellationToken);
    }
}

public sealed partial record HonuaContentPublicationVersion
{
    [JsonPropertyName("sourceMetadataRevision")]
    public long? SourceMetadataRevision { get; init; }

    [JsonPropertyName("sourceMetadataEtag")]
    public string? SourceMetadataEtag { get; init; }
}

public sealed partial record HonuaRepublishContentRequest
{
    [JsonPropertyName("sourceMetadataRevision")]
    public long? SourceMetadataRevision { get; init; }

    [JsonPropertyName("sourceMetadataEtag")]
    public string? SourceMetadataEtag { get; init; }
}
