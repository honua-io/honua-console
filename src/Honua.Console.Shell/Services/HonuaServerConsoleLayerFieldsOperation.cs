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
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
    }

    [ActivatorUtilitiesConstructor]
    public HonuaServerConsoleLayerFieldsOperation(
        IHonuaAdminOperateClient client,
        IServiceProvider serviceProvider)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _syncHttpClient = CreateSyncHttpClient(client, serviceProvider);
        _ownsSyncHttpClient = _syncHttpClient is not null;
    }

    public HonuaServerConsoleLayerFieldsOperation(
        IHonuaAdminOperateClient client,
        HttpClient? syncHttpClient,
        string? adminApiKey = null)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _syncHttpClient = syncHttpClient;
        _adminApiKey = string.IsNullOrWhiteSpace(adminApiKey) ? null : adminApiKey.Trim();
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
                        RangeMin = FormatScalar(field.Domain?.Range?.ElementAtOrDefault(0)),
                        RangeMax = FormatScalar(field.Domain?.Range?.ElementAtOrDefault(1)),
                        MergePolicy = field.Domain?.MergePolicy,
                        SplitPolicy = field.Domain?.SplitPolicy,
                        DefaultValueText = FormatScalar(field.DefaultValue),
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
        ConsoleCodedValueDomainChange change,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(change);
        var (fieldName, domainName, codedValues) = (change.FieldName, change.DomainName, change.CodedValues);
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
            : WithCodedValues(current, codedValues) with
            {
                Name = string.IsNullOrWhiteSpace(domainName) ? fieldName : domainName,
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

        var (range, rangeFailure) = ParseRange(authoring);
        if (rangeFailure is not null)
        {
            return rangeFailure;
        }

        HonuaAdminFieldDomain? edited = authoring.Kind switch
        {
            // An empty coded-value list clears the domain, as in SetCodedValueDomainAsync.
            ConsoleDomainKind.CodedValue when authoring.CodedValues.Count > 0 => WithCodedValues(current, authoring.CodedValues),
            ConsoleDomainKind.Range => (SameKindDomain(current.Domain, ConsoleDomainKind.Range) ?? new()) with { Type = "range", Range = range, CodedValues = [] },
            _ => null,
        };
        var domain = edited is null
            ? null
            : edited with
            {
                Name = string.IsNullOrWhiteSpace(authoring.DomainName) ? fieldName : authoring.DomainName,
                MergePolicy = mergePolicy ?? current.Domain?.MergePolicy,
                SplitPolicy = splitPolicy ?? current.Domain?.SplitPolicy,
            };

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
            Detail = DomainIssueDetail(issue, fieldName),
        };
    }

    public async Task<ConsoleSetDomainResult> SetFieldConfigurationAsync(
        int layerId,
        ConsoleFieldConfigurationChange change,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(change);
        var (fieldName, alias, hidden) = (change.FieldName, change.Alias, change.Hidden);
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
            Detail = ConfigurationIssueDetail(issue, fieldName),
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
            return new() { Succeeded = true, State = "Unchanged", Detail = "No field changes to save." };
        }

        if (changes.Count == 1)
        {
            return await SetFieldConfigurationAsync(layerId, changes[0], cancellationToken)
                .ConfigureAwait(false);
        }

        var currentResult = await _client.GetLayerFieldsAsync(layerId, cancellationToken).ConfigureAwait(false);
        if (currentResult.Data is null)
        {
            return Failure(
                currentResult.Issue?.State ?? "Unavailable",
                currentResult.Issue?.Detail ?? "The current field configuration could not be read before updating it.");
        }

        var (updates, validationFailure) = BuildBatchFieldUpdates(currentResult.Data.Fields, changes);
        if (validationFailure is not null)
        {
            return validationFailure;
        }

        var result = await _client.UpdateLayerFieldsAsync(layerId, new HonuaAdminLayerFieldsUpdate { Fields = updates! }, cancellationToken)
            .ConfigureAwait(false);
        return result.Data is not null
            ? new() { Succeeded = true, State = "Updated", Detail = $"Saved configuration changes for {updates!.Count} field(s)." }
            : Failure(result.Issue?.State ?? "Unavailable", result.Issue?.Detail ?? "The Honua server did not accept the field configuration update.");
    }

    private static (List<HonuaAdminLayerFieldUpdate>? Updates, ConsoleSetDomainResult? Failure) BuildBatchFieldUpdates(
        IReadOnlyList<HonuaAdminLayerField>? existingFields,
        IReadOnlyList<ConsoleFieldConfigurationChange> changes)
    {
        var currentByName = (existingFields ?? [])
            .Where(candidate => !string.IsNullOrWhiteSpace(candidate.Name))
            .ToDictionary(candidate => candidate.Name!, StringComparer.Ordinal);

        var updates = new List<HonuaAdminLayerFieldUpdate>(changes.Count);
        foreach (var change in changes)
        {
            if (string.IsNullOrWhiteSpace(change.FieldName))
            {
                return (null, Failure("Invalid", "Field name cannot be empty."));
            }

            if (!currentByName.TryGetValue(change.FieldName, out var current))
            {
                return (null, Failure("Missing", $"Field '{change.FieldName}' was not returned by the field metadata endpoint."));
            }

            updates.Add(new HonuaAdminLayerFieldUpdate
            {
                Name = change.FieldName,
                Alias = string.IsNullOrWhiteSpace(change.Alias) ? null : change.Alias.Trim(),
                Domain = current.Domain,
                Hidden = change.Hidden,
            });
        }

        return (updates, null);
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

        using var request = CreateSyncSchemaRequest(layerId);
        try
        {
            using var response = await _syncHttpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return InterpretSyncSchemaResponse(response.StatusCode, body);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException)
        {
            return SyncFailure("Unavailable", "The Honua server could not be reached to sync the table schema. Check that the server is running and try again.");
        }
        catch (JsonException)
        {
            return SyncFailure("Unavailable", "The Honua server returned an unexpected response while syncing the table schema.");
        }
    }

    private HttpRequestMessage CreateSyncSchemaRequest(int layerId)
    {
        var path = $"/api/v1/admin/metadata/layers/{layerId}/sync-schema";
        var requestUri = _syncHttpClient!.BaseAddress is not null
            ? new Uri(path, UriKind.Relative)
            : new Uri(_client.BaseUri, path);
        var request = new HttpRequestMessage(HttpMethod.Post, requestUri);
        if (_adminApiKey is not null)
        {
            request.Headers.TryAddWithoutValidation(ApiKeyHeader, _adminApiKey);
        }

        return request;
    }

    private static ConsoleSyncSchemaResult InterpretSyncSchemaResponse(HttpStatusCode statusCode, string body)
    {
        if (statusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed or HttpStatusCode.NotImplemented)
        {
            return ConsoleSyncSchemaResult.NotSupported(
                $"This Honua server does not expose schema sync yet (HTTP {(int)statusCode}). Upgrade honua-server to re-introspect PostGIS table columns.");
        }

        if (statusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            return SyncFailure(
                statusCode == HttpStatusCode.Unauthorized ? "Unauthorized" : "Forbidden",
                "You do not have permission to sync this layer's table schema.");
        }

        if ((int)statusCode is < 200 or >= 300)
        {
            var state = statusCode switch
            {
                HttpStatusCode.BadRequest => "Invalid",
                HttpStatusCode.Conflict => "Conflict",
                _ => "Unavailable",
            };
            return SyncFailure(state, ExtractErrorDetail(body) ?? $"The Honua server could not sync this layer's schema (HTTP {(int)statusCode}).");
        }

        return ParseSyncSchemaSuccess(body);
    }

    private static ConsoleSyncSchemaResult SyncFailure(string state, string detail) =>
        new() { Succeeded = false, State = state, Detail = detail };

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
            return new() { Succeeded = true, State = "Synced", Detail = "Table schema synced." };
        }

        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            return new() { Succeeded = true, State = "Synced", Detail = "Table schema synced." };
        }

        if (root.TryGetProperty("success", out var successProp) && successProp.ValueKind == JsonValueKind.False)
        {
            return SyncFailure("Rejected", ExtractErrorDetail(body) ?? "The Honua server rejected the schema sync request.");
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

        var result = new ConsoleSyncSchemaResult
        {
            Succeeded = true,
            State = "Synced",
            AddedFields = added,
            RemovedFields = removed,
            UpdatedFields = updated,
            TotalFieldCount = total,
        };
        return result with { Detail = FormatSyncSchemaSummary(result) };
    }

    private static string FormatSyncSchemaSummary(ConsoleSyncSchemaResult sync)
    {
        if (sync.AddedFields.Count == 0 && sync.RemovedFields.Count == 0 && sync.UpdatedFields.Count == 0)
        {
            return sync.TotalFieldCount > 0
                ? $"Schema is already up to date ({sync.TotalFieldCount} field(s))."
                : "Schema is already up to date.";
        }

        var summaryParts = new List<string>();
        if (sync.AddedFields.Count > 0) summaryParts.Add($"{sync.AddedFields.Count} added ({FormatFieldPreview(sync.AddedFields)})");
        if (sync.RemovedFields.Count > 0) summaryParts.Add($"{sync.RemovedFields.Count} removed ({FormatFieldPreview(sync.RemovedFields)})");
        if (sync.UpdatedFields.Count > 0) summaryParts.Add($"{sync.UpdatedFields.Count} updated ({FormatFieldPreview(sync.UpdatedFields)})");
        return $"Table schema synced: {string.Join(", ", summaryParts)}.";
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

    private static (JsonElement[]? Range, ConsoleSetDomainResult? Failure) ParseRange(ConsoleDomainAuthoring authoring)
    {
        if (authoring.Kind != ConsoleDomainKind.Range)
        {
            return (null, null);
        }

        if (JsonNumberText.Parse(authoring.RangeMin) is not { } minimum || JsonNumberText.Parse(authoring.RangeMax) is not { } maximum)
        {
            return (null, Failure("Invalid", $"Enter both a minimum and maximum for the range domain on '{authoring.FieldName}'."));
        }

        return JsonNumberText.AreInOrder(minimum, maximum)
            ? ([minimum, maximum], null)
            : (null, Failure("Invalid", $"The range minimum must be ≤ the maximum on '{authoring.FieldName}'."));
    }

    // Starts from the stored domain and coded values of the same kind, so unknown members stay on edits
    // without carrying over when the operator switches between range and coded-value domains.
    private static HonuaAdminFieldDomain WithCodedValues(HonuaAdminLayerField current, IReadOnlyList<ConsoleCodedValue> codedValues)
    {
        var previous = SameKindDomain(current.Domain, ConsoleDomainKind.CodedValue);
        var stored = (previous?.CodedValues ?? [])
            .GroupBy(value => CodeKey(FormatCode(value.Code), current.Type), StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        return (previous ?? new()) with
        {
            Type = "codedValue",
            Range = null,
            CodedValues = codedValues
                .Select(value => (stored.GetValueOrDefault(CodeKey(value.Code, current.Type)) ?? new()) with
                {
                    Code = ParseCode(value.Code, current.Type),
                    Name = value.Label
                })
                .ToArray(),
        };
    }

    private static HonuaAdminFieldDomain? SameKindDomain(HonuaAdminFieldDomain? current, ConsoleDomainKind kind) =>
        MapDomainKind(current) == kind ? current : null;

    private static string CodeKey(string code, string? fieldType) =>
        IsNumericField(fieldType) && JsonNumberText.Parse(code) is { } number ? JsonNumberText.KeyOf(number) : code;

    private static string FormatCode(JsonElement code) => code.ValueKind switch
    {
        JsonValueKind.String => code.GetString() ?? string.Empty,
        JsonValueKind.Undefined => string.Empty,
        _ => code.GetRawText(),
    };

    private static bool CanParseCode(string code, string? fieldType) =>
        !IsNumericField(fieldType) || JsonNumberText.Parse(code) is not null;

    private static JsonElement ParseCode(string code, string? fieldType) =>
        IsNumericField(fieldType) && JsonNumberText.Parse(code) is { } number
            ? number
            : JsonSerializer.SerializeToElement(code);

    // The admin fields endpoint reports honua-server's own type names; GeoServices names come from imported metadata.
    private static readonly string[] NumericFieldTypes =
    [
        "Integer", "BigInteger", "Double", "Float", "Decimal",
        "esriFieldTypeSmallInteger", "esriFieldTypeInteger", "esriFieldTypeBigInteger", "esriFieldTypeSingle",
        "esriFieldTypeDouble", "esriFieldTypeOID"
    ];

    internal static bool IsNumericField(string? fieldType) =>
        NumericFieldTypes.Contains(fieldType, StringComparer.OrdinalIgnoreCase);

    // Until honua-server accepts range domains on this endpoint it refuses them with this text.
    private const string RangeRefusalText = "must use type 'codedValue'";

    private static bool IsRangeRefusal(HonuaAdminEndpointIssue? issue) =>
        issue?.Detail?.Contains(RangeRefusalText, StringComparison.Ordinal) == true;

    private static string DomainIssueDetail(HonuaAdminEndpointIssue? issue, string fieldName) => IsRangeRefusal(issue)
        ? $"This honua-server does not accept range domains from the Console yet, so the range on '{fieldName}' was not saved. Use a coded-value domain, or keep the range set by import."
        : issue?.Detail ?? "The Honua server did not accept the field-domain update.";

    private static string ConfigurationIssueDetail(HonuaAdminEndpointIssue? issue, string fieldName) => IsRangeRefusal(issue)
        ? $"The alias and Hidden change on '{fieldName}' was not saved: this honua-server re-checks the field's stored range domain on every change and does not accept range domains from the Console yet. The field is unchanged."
        : issue?.Detail ?? "The Honua server did not accept the field configuration update.";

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

    // Renders a persisted JSON scalar back to the text the editor binds. JSON strings are shown
    // without quotes (the operator typed them unquoted); other scalars use their JSON text.
    private static string? FormatScalar(JsonElement? value)
    {
        if (value is not { } element || element.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return null;
        }

        return element.ValueKind == JsonValueKind.String
            ? element.GetString()
            : element.GetRawText();
    }

    private static string DescribeAuthoring(string fieldName, ConsoleDomainAuthoring authoring, HonuaAdminFieldDomain? domain)
    {
        var parts = new List<string>();
        parts.Add(domain switch
        {
            { Type: "range", Range: { } r } => $"Set a range domain [{r[0].GetRawText()}, {r[1].GetRawText()}]",
            { Type: "codedValue", CodedValues: { } cv } => $"Set a coded-value domain with {cv.Count} value(s)",
            null when authoring.Kind == ConsoleDomainKind.None => "Cleared the domain",
            _ => "Updated the domain",
        });

        if (!string.IsNullOrWhiteSpace(authoring.MergePolicy) || !string.IsNullOrWhiteSpace(authoring.SplitPolicy))
        {
            parts.Add($"policies (merge={domain?.MergePolicy ?? "—"}, split={domain?.SplitPolicy ?? "—"})");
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
