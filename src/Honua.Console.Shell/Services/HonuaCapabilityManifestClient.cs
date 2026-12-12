using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Honua.Console.Shell.Services;

public interface IHonuaCapabilityManifestClient
{
    Task<CapabilityManifest> GetManifestAsync(CancellationToken cancellationToken = default);
}

public sealed class HonuaCapabilityManifestClient : IHonuaCapabilityManifestClient
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
    };

    private readonly HttpClient _http;

    public HonuaCapabilityManifestClient(HttpClient http)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
    }

    public async Task<CapabilityManifest> GetManifestAsync(CancellationToken cancellationToken = default)
    {
        using var response = await _http.GetAsync("/api/v1/capabilities/manifest", cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var manifest = await response.Content.ReadFromJsonAsync<CapabilityManifest>(SerializerOptions, cancellationToken).ConfigureAwait(false);
        return manifest ?? throw new InvalidOperationException("Server capability manifest response was empty.");
    }
}

public sealed record CapabilityManifest
{
    [JsonPropertyName("schemaVersion")] public string? SchemaVersion { get; init; }
    [JsonPropertyName("capabilities")] public IReadOnlyList<CapabilityEntry>? Capabilities { get; init; }
    [JsonPropertyName("packages")] public CapabilityPackages? Packages { get; init; }
}

public sealed record CapabilityEntry
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;
    [JsonPropertyName("available")] public bool Available { get; init; }
    [JsonPropertyName("supported")] public bool Supported { get; init; }
    [JsonPropertyName("reasonCode")] public string? ReasonCode { get; init; }
    [JsonPropertyName("optInRequired")] public bool OptInRequired { get; init; }
    [JsonPropertyName("lifecycle")] public string? Lifecycle { get; init; }
}

public sealed record CapabilityPackages
{
    [JsonPropertyName("families")] public IReadOnlyList<CapabilityPackageFamily>? Families { get; init; }
}

public sealed record CapabilityPackageFamily
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;
    [JsonPropertyName("supported")] public bool Supported { get; init; }
}
