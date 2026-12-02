using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Services;

public sealed class HonuaServerConsoleLayerFieldsOperation : IConsoleLayerFieldsOperation, IDisposable
{
    private const string ApiKeyHeader = "X-API-Key";

    private readonly IHonuaAdminOperateClient _client;
    private readonly HttpClient? _syncHttpClient;
    private readonly bool _ownsSyncHttpClient;
    private readonly string? _adminApiKey;

    public HonuaServerConsoleLayerFieldsOperation(IHonuaAdminOperateClient client)
        : this(client, syncHttpClient: null, adminApiKey: null, ownsSyncHttpClient: false)
    {
    }

    [ActivatorUtilitiesConstructor]
    public HonuaServerConsoleLayerFieldsOperation(
        IHonuaAdminOperateClient client,
        IServiceProvider serviceProvider)
        : this(
            client,
            CreateSyncHttpClient(client, serviceProvider),
            adminApiKey: null,
            ownsSyncHttpClient: true)
    {
    }

    public HonuaServerConsoleLayerFieldsOperation(
        IHonuaAdminOperateClient client,
        HttpClient? syncHttpClient,
        string? adminApiKey = null)
        : this(client, syncHttpClient, adminApiKey, ownsSyncHttpClient: false)
    {
    }

    private HonuaServerConsoleLayerFieldsOperation(
        IHonuaAdminOperateClient client,
        HttpClient? syncHttpClient,
        string? adminApiKey,
        bool ownsSyncHttpClient)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _syncHttpClient = syncHttpClient;
        _adminApiKey = string.IsNullOrWhiteSpace(adminApiKey) ? null : adminApiKey.Trim();
        _ownsSyncHttpClient = ownsSyncHttpClient && syncHttpClient is not null;
    }

    public void Dispose()
    {
        if (_ownsSyncHttpClient)
        {
            _syncHttpClient?.Dispose();
        }
    }

    public async Task<ConsoleLayerFields> GetFieldsAsync(int layerId, CancellationToken cancellationToken = default)
    {
        var result = await _client.GetLayerFieldsAsync(layerId, cancellationToken).ConfigureAwait(false);
        if (result.Data is { } data)
        {
            return new ConsoleLayerFields
            {
                Bound = true,
                LayerId = data.LayerId,
                Fields = (data.Fields ?? [])
                    .Where(field => !string.IsNullOrWhiteSpace(field.Name))
                    .Select(field => new ConsoleLayerField
                    {
                        Name = field.Name!,
                        Type = field.Type,
                        Alias = field.Alias,
                        DomainName = field.Domain?.Name,
                        DomainKind = MapDomainKind(field.Domain),
                        CodedValues = (field.Domain?.CodedValues ?? [])
                            .Select(cv => new ConsoleCodedValue(FormatCode(cv.Code), cv.Name ?? string.Empty))
                            .ToArray(),
                        RangeMin = field.Domain?.Range is { Count: >= 1 } range ? range[0] : null,
                        RangeMax = field.Domain?.Range is { Count: >= 2 } range2 ? range2[1] : null,
                        MergePolicy = field.Domain?.MergePolicy,
                        SplitPolicy = field.Domain?.SplitPolicy,
                        DefaultValueText = FormatDefaultValue(field.DefaultValue),
                        Hidden = field.Hidden,
                    })
                    .ToArray(),
            };
        }

        return ConsoleLayerFields.Unbound(
            result.Issue?.Detail ?? "The Honua server did not return field configuration for this layer.");
    }

    public async Task<ConsoleSetDomainResult> SetCodedValueDomainAsync(
        int layerId,
        string fieldName,
        string domainName,
        IReadOnlyList<ConsoleCodedValue> codedValues,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fieldName);

        var currentResult = await GetCurrentFieldAsync(layerId, fieldName, cancellationToken).ConfigureAwait(false);
        if (currentResult.Field is not { } current)
        {
            return currentResult.Failure!;
        }

        if (codedValues.Any(cv => !CanParseCode(cv.Code, current.Type)))
        {
            return Failure("Invalid", $"Every code for numeric field '{fieldName}' must be a JSON number.");
        }

        // An empty coded-value list clears the domain (Domain = null); otherwise set a codedValue domain.
        HonuaAdminFieldDomain? domain = codedValues.Count == 0
            ? null
            : new HonuaAdminFieldDomain
            {
                Name = string.IsNullOrWhiteSpace(domainName) ? fieldName : domainName,
                Type = "codedValue",
                CodedValues = codedValues
                    .Select(cv => new HonuaAdminCodedValue { Code = ParseCode(cv.Code, current.Type), Name = cv.Label })
                    .ToArray(),
            };

        var request = new HonuaAdminLayerFieldsUpdate
        {
            Fields = [new HonuaAdminLayerFieldUpdate { Name = fieldName, Alias = current.Alias, Domain = domain }],
        };

        var result = await _client.UpdateLayerFieldsAsync(layerId, request, cancellationToken).ConfigureAwait(false);
        if (result.Data is not null)
        {
            return new ConsoleSetDomainResult
            {
                Succeeded = true,
                State = "Updated",
                Detail = domain is null
                    ? $"Cleared the domain on '{fieldName}'."
                    : $"Set a coded-value domain with {codedValues.Count} value(s) on '{fieldName}'.",
            };
        }

        var issue = result.Issue;
        return new ConsoleSetDomainResult
        {
            Succeeded = false,
            State = issue?.State ?? "Unavailable",
            Detail = issue?.Detail ?? "The Honua server did not accept the field-domain update.",
        };
    }

    public async Task<ConsoleSetDomainResult> SetDomainAsync(
        int layerId,
        ConsoleDomainAuthoring authoring,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(authoring);
        ArgumentException.ThrowIfNullOrWhiteSpace(authoring.FieldName);

        var fieldName = authoring.FieldName;
        var mergePolicy = string.IsNullOrWhiteSpace(authoring.MergePolicy) ? null : authoring.MergePolicy.Trim();
        var splitPolicy = string.IsNullOrWhiteSpace(authoring.SplitPolicy) ? null : authoring.SplitPolicy.Trim();

        if (authoring.DefaultValueIntent != ConsoleDefaultValueIntent.Unchanged)
        {
            return Failure("Unsupported",
                $"The field metadata endpoint does not support changing the default value on '{fieldName}'.");
        }

        var currentResult = await GetCurrentFieldAsync(layerId, fieldName, cancellationToken).ConfigureAwait(false);
        if (currentResult.Field is not { } current)
        {
            return currentResult.Failure!;
        }

        if (authoring.Kind == ConsoleDomainKind.CodedValue &&
            authoring.CodedValues.Any(cv => !CanParseCode(cv.Code, current.Type)))
        {
            return Failure("Invalid", $"Every code for numeric field '{fieldName}' must be a JSON number.");
        }

        HonuaAdminFieldDomain? domain = authoring.Kind switch
        {
            // An empty coded-value list clears the domain (Domain = null) — mirrors SetCodedValueDomainAsync.
            ConsoleDomainKind.CodedValue when authoring.CodedValues.Count > 0 => new HonuaAdminFieldDomain
            {
                Name = string.IsNullOrWhiteSpace(authoring.DomainName) ? fieldName : authoring.DomainName,
                Type = "codedValue",
                CodedValues = authoring.CodedValues
                    .Select(cv => new HonuaAdminCodedValue { Code = ParseCode(cv.Code, current.Type), Name = cv.Label })
                    .ToArray(),
                MergePolicy = mergePolicy,
                SplitPolicy = splitPolicy,
            },
            ConsoleDomainKind.Range when authoring.RangeMin is { } min && authoring.RangeMax is { } max =>
                new HonuaAdminFieldDomain
                {
                    Name = string.IsNullOrWhiteSpace(authoring.DomainName) ? fieldName : authoring.DomainName,
                    Type = "range",
                    Range = [min, max],
                    MergePolicy = mergePolicy,
                    SplitPolicy = splitPolicy,
                },
            _ => null,
        };

        // Validate a range domain before issuing the PUT so the operator gets an honest local message rather
        // than a server round-trip for an obviously invalid bound.
        if (authoring.Kind == ConsoleDomainKind.Range)
        {
            if (authoring.RangeMin is not { } rmin || authoring.RangeMax is not { } rmax)
            {
                return Failure("Invalid", $"Enter both a minimum and maximum for the range domain on '{fieldName}'.");
            }

            if (rmin > rmax)
            {
                return Failure("Invalid", $"The range minimum must be ≤ the maximum on '{fieldName}'.");
            }
        }

        var update = new HonuaAdminLayerFieldUpdate
        {
            Name = fieldName,
            Alias = current.Alias,
            Domain = domain,
        };

        var request = new HonuaAdminLayerFieldsUpdate { Fields = [update] };
        var result = await _client.UpdateLayerFieldsAsync(layerId, request, cancellationToken).ConfigureAwait(false);
        if (result.Data is not null)
        {
            return new ConsoleSetDomainResult
            {
                Succeeded = true,
                State = "Updated",
                Detail = DescribeAuthoring(fieldName, authoring, domain),
            };
        }

        var issue = result.Issue;
        return new ConsoleSetDomainResult
        {
            Succeeded = false,
            State = issue?.State ?? "Unavailable",
            Detail = issue?.Detail ?? "The Honua server did not accept the field-domain update.",
        };
    }

    public async Task<ConsoleSetDomainResult> SetFieldConfigurationAsync(
        int layerId,
        string fieldName,
        string? alias,
        bool hidden,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fieldName);

        var currentResult = await GetCurrentFieldAsync(layerId, fieldName, cancellationToken).ConfigureAwait(false);
        if (currentResult.Field is not { } current)
        {
            return currentResult.Failure!;
        }

        // The endpoint replaces alias and domain together, so carry the domain read above while changing the
        // alias/visibility. An empty alias is normalized to null to explicitly clear the prior override.
        var normalizedAlias = string.IsNullOrWhiteSpace(alias) ? null : alias.Trim();
        var request = new HonuaAdminLayerFieldsUpdate
        {
            Fields =
            [
                new HonuaAdminLayerFieldUpdate
                {
                    Name = fieldName,
                    Alias = normalizedAlias,
                    Domain = current.Domain,
                    Hidden = hidden,
                }
            ],
        };

        var result = await _client.UpdateLayerFieldsAsync(layerId, request, cancellationToken).ConfigureAwait(false);
        if (result.Data is not null)
        {
            return new ConsoleSetDomainResult
            {
                Succeeded = true,
                State = "Updated",
                Detail = $"Set alias '{normalizedAlias ?? "(none)"}' and {(hidden ? "hidden" : "visible")} on '{fieldName}'.",
            };
        }

        var issue = result.Issue;
        return new ConsoleSetDomainResult
        {
            Succeeded = false,
            State = issue?.State ?? "Unavailable",
            Detail = issue?.Detail ?? "The Honua server did not accept the field configuration update.",
        };
    }

    public async Task<ConsoleSetDomainResult> SetFieldsConfigurationAsync(
        int layerId,
        IReadOnlyList<ConsoleFieldConfigurationChange> changes,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(changes);
        if (changes.Count == 0)
        {
            return new ConsoleSetDomainResult
            {
                Succeeded = true,
                State = "Unchanged",
                Detail = "No field changes to save.",
            };
        }

        if (changes.Count == 1)
        {
            var single = changes[0];
            return await SetFieldConfigurationAsync(
                    layerId,
                    single.FieldName,
                    single.Alias,
                    single.Hidden,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        var currentResult = await _client.GetLayerFieldsAsync(layerId, cancellationToken).ConfigureAwait(false);
        if (currentResult.Data is null)
        {
            return Failure(
                currentResult.Issue?.State ?? "Unavailable",
                currentResult.Issue?.Detail ?? "The current field configuration could not be read before updating it.");
        }

        var currentByName = (currentResult.Data.Fields ?? [])
            .Where(candidate => !string.IsNullOrWhiteSpace(candidate.Name))
            .ToDictionary(candidate => candidate.Name!, StringComparer.Ordinal);

        var updates = new List<HonuaAdminLayerFieldUpdate>(changes.Count);
        foreach (var change in changes)
        {
            if (string.IsNullOrWhiteSpace(change.FieldName))
            {
                return Failure("Invalid", "Field name cannot be empty.");
            }

            if (!currentByName.TryGetValue(change.FieldName, out var current))
            {
                return Failure("Missing", $"Field '{change.FieldName}' was not returned by the field metadata endpoint.");
            }

            var normalizedAlias = string.IsNullOrWhiteSpace(change.Alias) ? null : change.Alias.Trim();
            updates.Add(new HonuaAdminLayerFieldUpdate
            {
                Name = change.FieldName,
                Alias = normalizedAlias,
                Domain = current.Domain,
                Hidden = change.Hidden,
            });
        }

        var request = new HonuaAdminLayerFieldsUpdate { Fields = updates };
        var result = await _client.UpdateLayerFieldsAsync(layerId, request, cancellationToken).ConfigureAwait(false);
        if (result.Data is not null)
        {
            return new ConsoleSetDomainResult
            {
                Succeeded = true,
                State = "Updated",
                Detail = $"Saved configuration changes for {updates.Count} field(s).",
            };
        }

        var issue = result.Issue;
        return new ConsoleSetDomainResult
        {
            Succeeded = false,
            State = issue?.State ?? "Unavailable",
            Detail = issue?.Detail ?? "The Honua server did not accept the field configuration update.",
        };
    }

    public async Task<ConsoleSyncSchemaResult> SyncSchemaAsync(
        int layerId,
        CancellationToken cancellationToken = default)
    {
        if (_syncHttpClient is null)
        {
            return ConsoleSyncSchemaResult.NotSupported(
                "Schema sync is unavailable because no server HTTP client is bound for this connection.");
        }

        var path = $"/api/v1/admin/metadata/layers/{layerId}/sync-schema";
        var requestUri = _syncHttpClient.BaseAddress is not null
            ? new Uri(path, UriKind.Relative)
            : new Uri(_client.BaseUri, path);

        using var request = new HttpRequestMessage(HttpMethod.Post, requestUri);
        if (_adminApiKey is not null)
        {
            request.Headers.TryAddWithoutValidation(ApiKeyHeader, _adminApiKey);
        }

        try
        {
            using var response = await _syncHttpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

            if (response.StatusCode is HttpStatusCode.NotFound
                or HttpStatusCode.MethodNotAllowed
                or HttpStatusCode.NotImplemented)
            {
                return ConsoleSyncSchemaResult.NotSupported(
                    $"This Honua server does not expose schema sync yet (HTTP {(int)response.StatusCode}). Upgrade honua-server to re-introspect PostGIS table columns.");
            }

            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                return new ConsoleSyncSchemaResult
                {
                    Succeeded = false,
                    State = response.StatusCode == HttpStatusCode.Unauthorized ? "Unauthorized" : "Forbidden",
                    Detail = "You do not have permission to sync this layer's table schema.",
                };
            }

            if (!response.IsSuccessStatusCode)
            {
                var detail = ExtractErrorDetail(body);
                var state = response.StatusCode switch
                {
                    HttpStatusCode.BadRequest => "Invalid",
                    HttpStatusCode.Conflict => "Conflict",
                    _ => "Unavailable",
                };
                return new ConsoleSyncSchemaResult
                {
                    Succeeded = false,
                    State = state,
                    Detail = detail ?? $"The Honua server could not sync this layer's schema (HTTP {(int)response.StatusCode}).",
                };
            }

            return ParseSyncSchemaSuccess(body);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException)
        {
            return new ConsoleSyncSchemaResult
            {
                Succeeded = false,
                State = "Unavailable",
                Detail = "The Honua server could not be reached to sync the table schema. Check that the server is running and try again.",
            };
        }
        catch (JsonException)
        {
            return new ConsoleSyncSchemaResult
            {
                Succeeded = false,
                State = "Unavailable",
                Detail = "The Honua server returned an unexpected response while syncing the table schema.",
            };
        }
    }

    private static HttpClient? CreateSyncHttpClient(IHonuaAdminOperateClient client, IServiceProvider? serviceProvider)
    {
        if (serviceProvider is null || client.BaseUri is null)
        {
            return null;
        }

        if (serviceProvider.GetService<IHonuaServerBoundClientFactory>() is { } factory)
        {
            return factory.CreateServerBoundClient(client.BaseUri);
        }

        if (serviceProvider.GetService<IConsoleEnvironmentProfileStore>() is null
            || serviceProvider.GetService<IConsoleAccountSessionStore>() is null)
        {
            return null;
        }

        return HonuaServerClientFactory.Create(serviceProvider, client.BaseUri);
    }

    private static ConsoleSyncSchemaResult ParseSyncSchemaSuccess(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return new ConsoleSyncSchemaResult
            {
                Succeeded = true,
                State = "Synced",
                Detail = "Table schema synced.",
            };
        }

        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            return new ConsoleSyncSchemaResult
            {
                Succeeded = true,
                State = "Synced",
                Detail = "Table schema synced.",
            };
        }

        if (root.TryGetProperty("success", out var successProp)
            && successProp.ValueKind == JsonValueKind.False)
        {
            return new ConsoleSyncSchemaResult
            {
                Succeeded = false,
                State = "Rejected",
                Detail = ExtractErrorDetail(body) ?? "The Honua server rejected the schema sync request.",
            };
        }

        var payload = root.TryGetProperty("data", out var dataProp) && dataProp.ValueKind == JsonValueKind.Object
            ? dataProp
            : root;

        var added = ReadStringArray(payload, "addedFields");
        var removed = ReadStringArray(payload, "removedFields");
        var updated = ReadStringArray(payload, "updatedFields");
        var total = payload.TryGetProperty("fields", out var fieldsProp) && fieldsProp.ValueKind == JsonValueKind.Array
            ? fieldsProp.GetArrayLength()
            : 0;

        string detail;
        if (added.Count == 0 && removed.Count == 0 && updated.Count == 0)
        {
            detail = total > 0
                ? $"Schema is already up to date ({total} field(s))."
                : "Schema is already up to date.";
        }
        else
        {
            var summaryParts = new List<string>();
            if (added.Count > 0) summaryParts.Add($"{added.Count} added ({FormatFieldPreview(added)})");
            if (removed.Count > 0) summaryParts.Add($"{removed.Count} removed ({FormatFieldPreview(removed)})");
            if (updated.Count > 0) summaryParts.Add($"{updated.Count} updated ({FormatFieldPreview(updated)})");
            detail = $"Table schema synced: {string.Join(", ", summaryParts)}.";
        }

        return new ConsoleSyncSchemaResult
        {
            Succeeded = true,
            State = "Synced",
            Detail = detail,
            AddedFields = added,
            RemovedFields = removed,
            UpdatedFields = updated,
            TotalFieldCount = total,
        };
    }

    private static IReadOnlyList<string> ReadStringArray(JsonElement obj, string propertyName)
    {
        foreach (var prop in obj.EnumerateObject())
        {
            if (string.Equals(prop.Name, propertyName, StringComparison.OrdinalIgnoreCase)
                && prop.Value.ValueKind == JsonValueKind.Array)
            {
                var items = new List<string>();
                foreach (var item in prop.Value.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String && item.GetString() is { Length: > 0 } value)
                    {
                        items.Add(value);
                    }
                }

                return items;
            }
        }

        return [];
    }

    private static string FormatFieldPreview(IReadOnlyList<string> names)
    {
        const int maxShown = 4;
        if (names.Count <= maxShown)
        {
            return string.Join(", ", names);
        }

        return $"{string.Join(", ", names.Take(maxShown))}, +{names.Count - maxShown} more";
    }

    private static string? ExtractErrorDetail(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            foreach (var key in new[] { "detail", "message", "error", "title" })
            {
                foreach (var prop in doc.RootElement.EnumerateObject())
                {
                    if (string.Equals(prop.Name, key, StringComparison.OrdinalIgnoreCase)
                        && prop.Value.ValueKind == JsonValueKind.String)
                    {
                        var text = prop.Value.GetString();
                        if (!string.IsNullOrWhiteSpace(text))
                        {
                            return text.Trim();
                        }
                    }
                }
            }
        }
        catch (JsonException)
        {
        }

        return null;
    }

    private static ConsoleSetDomainResult Failure(string state, string detail) =>
        new() { Succeeded = false, State = state, Detail = detail };

    private async Task<(HonuaAdminLayerField? Field, ConsoleSetDomainResult? Failure)> GetCurrentFieldAsync(
        int layerId, string fieldName, CancellationToken cancellationToken)
    {
        var result = await _client.GetLayerFieldsAsync(layerId, cancellationToken).ConfigureAwait(false);
        if (result.Data is null)
        {
            return (null, Failure(result.Issue?.State ?? "Unavailable",
                result.Issue?.Detail ?? "The current field configuration could not be read before updating it."));
        }

        var field = (result.Data.Fields ?? []).FirstOrDefault(candidate =>
            string.Equals(candidate.Name, fieldName, StringComparison.Ordinal));
        return field is null
            ? (null, Failure("Missing", $"Field '{fieldName}' was not returned by the field metadata endpoint."))
            : (field, null);
    }

    private static string FormatCode(JsonElement code) => code.ValueKind switch
    {
        JsonValueKind.String => code.GetString() ?? string.Empty,
        JsonValueKind.Undefined => string.Empty,
        _ => code.GetRawText(),
    };

    private static bool CanParseCode(string code, string? fieldType) =>
        !IsNumericField(fieldType) || ParseJsonScalar(code)?.ValueKind == JsonValueKind.Number;

    private static JsonElement ParseCode(string code, string? fieldType)
    {
        if (IsNumericField(fieldType))
        {
            return ParseJsonScalar(code)!.Value;
        }

        return ParseJsonScalar(JsonSerializer.Serialize(code))!.Value;
    }

    private static bool IsNumericField(string? fieldType) => fieldType is
        "esriFieldTypeSmallInteger" or "esriFieldTypeInteger" or "esriFieldTypeSingle" or
        "esriFieldTypeDouble" or "esriFieldTypeOID";

    private static ConsoleDomainKind MapDomainKind(HonuaAdminFieldDomain? domain) =>
        domain?.Type switch
        {
            null => ConsoleDomainKind.None,
            var t when string.Equals(t, "range", StringComparison.OrdinalIgnoreCase) => ConsoleDomainKind.Range,
            var t when string.Equals(t, "codedValue", StringComparison.OrdinalIgnoreCase) => ConsoleDomainKind.CodedValue,
            // An unknown/absent type with coded values still reads as coded-value so the table renders it.
            _ when domain.CodedValues.Count > 0 => ConsoleDomainKind.CodedValue,
            _ when domain.Range is { Count: > 0 } => ConsoleDomainKind.Range,
            _ => ConsoleDomainKind.None,
        };

    // Renders a persisted JSON scalar default value back to the text the editor binds. JSON strings are shown
    // without quotes (the operator typed them unquoted); other scalars use their JSON text.
    private static string? FormatDefaultValue(JsonElement? value)
    {
        if (value is not { } element || element.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return null;
        }

        return element.ValueKind == JsonValueKind.String
            ? element.GetString()
            : element.GetRawText();
    }

    private static JsonElement? ParseJsonScalar(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string DescribeAuthoring(string fieldName, ConsoleDomainAuthoring authoring, HonuaAdminFieldDomain? domain)
    {
        var parts = new List<string>();
        parts.Add(domain switch
        {
            { Type: "range", Range: { } r } => string.Create(
                CultureInfo.InvariantCulture, $"Set a range domain [{r[0]}, {r[1]}]"),
            { Type: "codedValue", CodedValues: { } cv } => $"Set a coded-value domain with {cv.Count} value(s)",
            null when authoring.Kind == ConsoleDomainKind.None => "Cleared the domain",
            _ => "Updated the domain",
        });

        if (!string.IsNullOrWhiteSpace(authoring.MergePolicy) || !string.IsNullOrWhiteSpace(authoring.SplitPolicy))
        {
            parts.Add($"policies (merge={authoring.MergePolicy ?? "—"}, split={authoring.SplitPolicy ?? "—"})");
        }

        parts.Add(authoring.DefaultValueIntent switch
        {
            ConsoleDefaultValueIntent.Set => $"default '{authoring.DefaultValueText}'",
            ConsoleDefaultValueIntent.Clear => "cleared default",
            _ => null,
        } ?? string.Empty);

        var description = string.Join(", ", parts.Where(p => p.Length > 0));
        return $"{description} on '{fieldName}'.";
    }
}
