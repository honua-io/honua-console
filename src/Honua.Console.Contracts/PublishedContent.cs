using System.Text.Json.Serialization;

namespace Honua.Console.Contracts;

public sealed record HonuaPublishedContent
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
    // The management reads leave the document out; only the published route returns it.
    Task<HonuaAdminEndpointResult<HonuaPublishedContent>> GetPublishedContentAsync(
        string routeSlug,
        string versionId,
        CancellationToken cancellationToken = default);
}

public sealed partial class HonuaContentPublicationHttpClient
{
    private const string PublishedBase = "/api/v1/published";

    public Task<HonuaAdminEndpointResult<HonuaPublishedContent>> GetPublishedContentAsync(
        string routeSlug,
        string versionId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(routeSlug);
        ArgumentException.ThrowIfNullOrWhiteSpace(versionId);

        var route = string.Join('/', routeSlug.Split('/').Select(Uri.EscapeDataString));
        return SendAsync<HonuaPublishedContent>(
            () => new HttpRequestMessage(HttpMethod.Get, $"{PublishedBase}/{route}?version={Uri.EscapeDataString(versionId)}"),
            "GET /api/v1/published/{routeSlug}",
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
