using System.Globalization;
using System.Net;
using System.Text.Json;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Services;

public sealed class HonuaServerConsoleLayerRelationshipsOperation : IConsoleLayerRelationshipsOperation, IDisposable
{
    private readonly IHonuaAdminOperateClient _client;
    private readonly HttpClient? _httpClient;
    private readonly bool _ownsHttpClient;

    public HonuaServerConsoleLayerRelationshipsOperation(IHonuaAdminOperateClient client)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
    }

    public HonuaServerConsoleLayerRelationshipsOperation(IHonuaAdminOperateClient client, HttpClient httpClient)
        : this(client)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
    }

    [ActivatorUtilitiesConstructor]
    public HonuaServerConsoleLayerRelationshipsOperation(
        IHonuaAdminOperateClient client,
        IServiceProvider serviceProvider)
        : this(client)
    {
        ArgumentNullException.ThrowIfNull(serviceProvider);
        if (serviceProvider.GetService<IHonuaServerBoundClientFactory>() is not null
            || (serviceProvider.GetService<IConsoleEnvironmentProfileStore>() is not null
                && serviceProvider.GetService<IConsoleAccountSessionStore>() is not null))
        {
            _httpClient = HonuaServerClientFactory.Create(serviceProvider, client.BaseUri);
            _ownsHttpClient = true;
        }
    }

    public async Task<ConsoleLayerRelationships> GetRelationshipsAsync(
        int layerId,
        CancellationToken cancellationToken = default)
    {
        var result = await _client.GetLayerRelationshipsAsync(layerId, cancellationToken).ConfigureAwait(false);
        if (result.Data is { } data)
        {
            return new ConsoleLayerRelationships
            {
                Bound = true,
                LayerId = data.LayerId,
                Relationships = (data.Relationships ?? [])
                    .Select(Map)
                    .ToArray(),
            };
        }

        return ConsoleLayerRelationships.Unbound(
            result.Issue?.Detail ?? "The Honua server did not return relationships for this layer.");
    }

    public async Task<ConsoleSetRelationshipsResult> SetRelationshipsAsync(
        int layerId,
        IReadOnlyList<ConsoleLayerRelationship> relationships,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(relationships);

        var request = new HonuaAdminLayerRelationshipsUpdate
        {
            Relationships = relationships.Select(ToContract).ToArray(),
        };

        var result = await _client.UpdateLayerRelationshipsAsync(layerId, request, cancellationToken).ConfigureAwait(false);
        if (result.Data is { } data)
        {
            return new ConsoleSetRelationshipsResult
            {
                Succeeded = true,
                State = "Updated",
                Detail = relationships.Count == 0
                    ? "Cleared all relationships on this layer."
                    : $"Saved {relationships.Count} relationship(s) on this layer.",
                Stored = data.Relationships?.Select(Map).ToArray(),
            };
        }

        var issue = result.Issue is { StatusCode: >= 200 and < 300 } withoutData
            ? withoutData with { State = ConsoleWriteOutcome.UnverifiedState }
            : result.Issue?.AsWriteOutcome();
        return new ConsoleSetRelationshipsResult
        {
            Succeeded = false,
            State = issue?.State ?? "Unavailable",
            Detail = issue?.Detail ?? "The Honua server did not accept the relationships update.",
        };
    }

    public async Task<ConsoleLayerForeignKeys> GetForeignKeysAsync(
        int layerId,
        CancellationToken cancellationToken = default)
    {
        if (_httpClient is null)
        {
            return ConsoleLayerForeignKeys.Unsupported(
                "Foreign key detection requires a bound server HTTP client.");
        }

        var path = $"/api/v1/admin/metadata/layers/{layerId.ToString(CultureInfo.InvariantCulture)}/foreign-keys";
        try
        {
            var uri = HttpAdminAccessClient.ResolveEndpointUri(_httpClient.BaseAddress, path);
            using var response = await _httpClient.GetAsync(uri, cancellationToken).ConfigureAwait(false);
            return await ReadForeignKeysResponseAsync(layerId, response, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or IOException
            || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return ConsoleLayerForeignKeys.Unsupported(
                "Foreign key detection could not be reached. You can still configure relationships manually.");
        }
    }

    public void Dispose()
    {
        if (_ownsHttpClient)
        {
            _httpClient?.Dispose();
        }
    }

    private static async Task<ConsoleLayerForeignKeys> ReadForeignKeysResponseAsync(
        int layerId,
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed or HttpStatusCode.NotImplemented)
        {
            return ConsoleLayerForeignKeys.Unsupported(
                "Foreign key detection is not supported by this version of honua-server.");
        }

        if (!response.IsSuccessStatusCode)
        {
            return ConsoleLayerForeignKeys.Unsupported(
                $"Foreign key detection is unavailable (HTTP {(int)response.StatusCode}).");
        }

        var content = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        return ParseForeignKeysBody(layerId, content);
    }

    private static ConsoleLayerForeignKeys ParseForeignKeysBody(int layerId, string content)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return new ConsoleLayerForeignKeys { Supported = true, LayerId = layerId, ForeignKeys = [] };
        }

        using var doc = JsonDocument.Parse(content);
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
        {
            return ConsoleLayerForeignKeys.Unsupported("Unexpected response format from foreign-keys endpoint.");
        }

        var data = doc.RootElement.TryGetProperty("data", out var dataElement) && dataElement.ValueKind == JsonValueKind.Object
            ? dataElement
            : doc.RootElement;

        return new ConsoleLayerForeignKeys
        {
            Supported = true,
            LayerId = ReadInt(data, "storageLayerId") ?? ReadInt(data, "layerId") ?? layerId,
            SchemaName = ReadString(data, "schemaName"),
            TableName = ReadString(data, "tableName"),
            ForeignKeys = ParseSuggestions(data),
        };
    }

    private static List<ConsoleLayerForeignKeySuggestion> ParseSuggestions(JsonElement data)
    {
        var suggestions = new List<ConsoleLayerForeignKeySuggestion>();
        if (!data.TryGetProperty("foreignKeys", out var fkArray) || fkArray.ValueKind != JsonValueKind.Array)
        {
            return suggestions;
        }

        foreach (var item in fkArray.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Object)
            {
                suggestions.Add(ParseSuggestion(item));
            }
        }

        return suggestions;
    }

    private static ConsoleLayerForeignKeySuggestion ParseSuggestion(JsonElement item) => new()
    {
        ConstraintName = ReadString(item, "constraintName"),
        Direction = ReadString(item, "direction"),
        OriginField = ReadString(item, "originField"),
        DestinationField = ReadString(item, "destinationField"),
        RelatedSchemaName = ReadString(item, "relatedSchemaName"),
        RelatedTableName = ReadString(item, "relatedTableName"),
        RelatedStorageLayerId = ReadInt(item, "relatedStorageLayerId"),
        RelatedLayerId = ReadInt(item, "relatedLayerId"),
        RelatedLayerName = ReadString(item, "relatedLayerName"),
        SuggestedRole = ReadString(item, "suggestedRole"),
        SuggestedCardinality = ReadString(item, "suggestedCardinality"),
        SuggestedName = ReadString(item, "suggestedName"),
        AlreadyConfigured = ReadBool(item, "alreadyConfigured") ?? false,
    };

    private static HonuaAdminLayerRelationship ToContract(ConsoleLayerRelationship rel) => new()
    {
        Id = string.IsNullOrWhiteSpace(rel.Id) ? null : rel.Id,
        Name = rel.Name,
        Description = rel.Description,
        RelatedLayerId = rel.RelatedLayerId,
        Role = rel.Role,
        Cardinality = rel.Cardinality,
        OriginField = rel.OriginField,
        DestinationField = rel.DestinationField,
        EsriRelationshipId = rel.EsriRelationshipId,
        Composite = rel.Composite,
    };

    private static ConsoleLayerRelationship Map(HonuaAdminLayerRelationship rel) => new()
    {
        Id = rel.Id,
        Name = rel.Name,
        Description = rel.Description,
        RelatedLayerId = rel.RelatedLayerId,
        Role = rel.Role,
        Cardinality = rel.Cardinality,
        OriginField = rel.OriginField,
        DestinationField = rel.DestinationField,
        EsriRelationshipId = rel.EsriRelationshipId,
        Composite = rel.Composite,
    };

    private static string? ReadString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;

    private static int? ReadInt(JsonElement element, string name) =>
        element.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out var value)
            ? value
            : null;

    private static bool? ReadBool(JsonElement element, string name) =>
        element.TryGetProperty(name, out var prop) && prop.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? prop.GetBoolean()
            : null;
}
