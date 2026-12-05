using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Honua.Console.Contracts;

public enum DiscoveryMetadataTargetKind { Resource, Service }

public sealed record DiscoveryContactPoint
{
    public string? Name { get; init; }
    public string? Email { get; init; }
    public string? Url { get; init; }
    public string? Phone { get; init; }
}

public sealed record DiscoveryMetadataAddress
{
    private DiscoveryMetadataAddress(string path, DiscoveryMetadataTargetKind kind)
    {
        Path = path;
        Kind = kind;
    }

    internal string Path { get; }
    public DiscoveryMetadataTargetKind Kind { get; }

    public static DiscoveryMetadataAddress ForLayer(int layerId)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(layerId);
        return new($"/api/v1/admin/metadata/layers/{layerId.ToString(CultureInfo.InvariantCulture)}/discovery",
            DiscoveryMetadataTargetKind.Resource);
    }

    public static DiscoveryMetadataAddress ForService(string serviceName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceName);
        return new($"/api/v1/admin/services/{Uri.EscapeDataString(serviceName)}/discovery", DiscoveryMetadataTargetKind.Service);
    }
}

public sealed record DiscoveryMetadataUpdateRequest
{
    public required string Etag { get; init; }
    public string? Title { get; init; }
    public string? Description { get; init; }
    public string[] Keywords { get; init; } = [];

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? License { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Attribution { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Publisher { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DiscoveryContactPoint? ContactPoint { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Fees { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AccessConstraints { get; init; }

    // Replaces every stored custom value when sent; left out, the stored values are kept.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<string, JsonElement>? CustomFields { get; init; }
}

// A field the environment declares for metadata. Type is string, number, boolean, date, enum or stringList.
public sealed record DiscoveryCustomFieldSchema
{
    public string Name { get; init; } = string.Empty;
    public string? Title { get; init; }
    public string? Description { get; init; }
    public string Type { get; init; } = "string";
    public bool Required { get; init; }
    public IReadOnlyList<string> AllowedValues { get; init; } = [];
}

public sealed record DiscoveryMetadataResponse
{
    public required string Etag { get; init; }
    public required string EntityId { get; init; }
    public string? Title { get; init; }
    public string? Description { get; init; }
    public IReadOnlyList<string> Keywords { get; init; } = [];
    public string? License { get; init; }
    public string? Attribution { get; init; }
    public string? Publisher { get; init; }
    public DiscoveryContactPoint? ContactPoint { get; init; }
    public string? Fees { get; init; }
    public string? AccessConstraints { get; init; }
    public IReadOnlyList<DiscoveryPublicationImpact> AffectedPublications { get; init; } = [];
    public IReadOnlyDictionary<string, JsonElement> CustomFields { get; init; } = new Dictionary<string, JsonElement>();
    public IReadOnlyList<DiscoveryCustomFieldSchema> CustomFieldSchemas { get; init; } = [];
}

public sealed record DiscoveryPublicationImpact(string PublicationId, string ServiceName, string Identifier)
{
    public int? PreviewStorageLayerId { get; init; }
}

public interface IHonuaDiscoveryMetadataClient
{
    Task<HonuaAdminEndpointResult<DiscoveryMetadataResponse>> ReadDiscoveryAsync(
        DiscoveryMetadataAddress address, CancellationToken cancellationToken = default);
    Task<HonuaAdminEndpointResult<DiscoveryMetadataResponse>> UpdateDiscoveryAsync(
        DiscoveryMetadataAddress address, DiscoveryMetadataUpdateRequest request, CancellationToken cancellationToken = default);
}

public sealed partial class HonuaAdminOperateHttpClient : IHonuaDiscoveryMetadataClient
{
    public Task<HonuaAdminEndpointResult<DiscoveryMetadataResponse>> ReadDiscoveryAsync(
        DiscoveryMetadataAddress address, CancellationToken cancellationToken = default) =>
        GetEnvelopeAsync<DiscoveryMetadataResponse>(address.Path, $"GET {address.Path}", cancellationToken);

    public Task<HonuaAdminEndpointResult<DiscoveryMetadataResponse>> UpdateDiscoveryAsync(
        DiscoveryMetadataAddress address, DiscoveryMetadataUpdateRequest request, CancellationToken cancellationToken = default) =>
        SendEnvelopeAsync<DiscoveryMetadataResponse>(() => JsonRequest(HttpMethod.Put, address.Path, request),
            $"PUT {address.Path}", cancellationToken);
}
