using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Services;

public sealed class HonuaServerConsoleLayerMetadataOperation : IConsoleLayerMetadataOperation, IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly IHonuaAdminOperateClient _client;
    private readonly HttpClient? _httpClient;
    private readonly bool _ownsHttpClient;

    public HonuaServerConsoleLayerMetadataOperation(IHonuaAdminOperateClient client)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
    }

    public HonuaServerConsoleLayerMetadataOperation(IHonuaAdminOperateClient client, HttpClient httpClient)
        : this(client)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
    }

    [ActivatorUtilitiesConstructor]
    public HonuaServerConsoleLayerMetadataOperation(
        IHonuaAdminOperateClient client,
        IServiceProvider serviceProvider)
        : this(client)
    {
        ArgumentNullException.ThrowIfNull(serviceProvider);
        if (CanCreateServerBoundHttpClient(serviceProvider))
        {
            _httpClient = HonuaServerClientFactory.Create(serviceProvider, client.BaseUri);
            _ownsHttpClient = true;
        }
    }

    public async Task<ConsoleLayerSettingsSnapshot> GetSettingsAsync(
        string? serviceName,
        int layerId,
        CancellationToken cancellationToken = default)
    {
        if (_httpClient is null)
        {
            return ConsoleLayerSettingsSnapshot.Unavailable(
                "Current settings cannot be read without a bound server HTTP client.");
        }

        var editingHydrated = false;
        var displayHydrated = false;
        double? minScale = null;
        double? maxScale = null;
        string? displayField = null;
        string? timeField = null;
        string? globalIdField = null;
        bool? supportsAttachments = null;
        bool? allowCreate = null;
        bool? allowUpdate = null;
        bool? allowDelete = null;

        if (!string.IsNullOrWhiteSpace(serviceName))
        {
            var metadataPath =
                $"/api/v1/admin/services/{Uri.EscapeDataString(serviceName)}/layers/{layerId.ToString(CultureInfo.InvariantCulture)}/metadata";
            using var metadataDoc = await TryGetJsonDataAsync(metadataPath, cancellationToken).ConfigureAwait(false);
            if (metadataDoc is not null)
            {
                var root = metadataDoc.RootElement;
                if (TryGetObject(root, "editingPolicy", out var policy))
                {
                    editingHydrated = true;
                    allowCreate = ReadNullableBool(policy, "allowCreate");
                    allowUpdate = ReadNullableBool(policy, "allowUpdate");
                    allowDelete = ReadNullableBool(policy, "allowDelete");
                    supportsAttachments = ReadNullableBool(policy, "supportsAttachments");
                    globalIdField = ReadNullableString(policy, "globalIdField");
                }

                if (TryGetObject(root, "display", out var display))
                {
                    displayHydrated = true;
                    minScale = ReadNullableDouble(display, "minScale");
                    maxScale = ReadNullableDouble(display, "maxScale");
                    displayField = ReadNullableString(display, "displayField");
                }

                if (TryGetObject(root, "timeInfo", out var timeInfo))
                {
                    timeField = ReadNullableString(timeInfo, "startTimeField")
                        ?? ReadNullableString(timeInfo, "timeField");
                }
            }
        }

        // Fall back to the storage-layer display endpoint when not a FeatureServer layer
        // or when the service-layer metadata response did not include display settings.
        if (!displayHydrated)
        {
            var displayPath = $"/api/v1/admin/metadata/layers/{layerId.ToString(CultureInfo.InvariantCulture)}/display";
            using var displayDoc = await TryGetJsonDataAsync(displayPath, cancellationToken).ConfigureAwait(false);
            if (displayDoc is not null)
            {
                var root = displayDoc.RootElement;
                var displaySource = TryGetObject(root, "display", out var nested) ? nested : root;
                displayHydrated = true;
                minScale = ReadNullableDouble(displaySource, "minScale");
                maxScale = ReadNullableDouble(displaySource, "maxScale");
                displayField = ReadNullableString(displaySource, "displayField");

                if (timeField is null && TryGetObject(root, "timeInfo", out var timeInfo))
                {
                    timeField = ReadNullableString(timeInfo, "startTimeField")
                        ?? ReadNullableString(timeInfo, "timeField");
                }
            }
        }

        if (!editingHydrated && !displayHydrated)
        {
            return ConsoleLayerSettingsSnapshot.Unavailable(
                "This server did not return hydrated layer settings.");
        }

        return new ConsoleLayerSettingsSnapshot
        {
            Hydrated = true,
            EditingHydrated = editingHydrated,
            DisplayHydrated = displayHydrated,
            LayerId = layerId,
            ServiceName = serviceName,
            MinScale = minScale,
            MaxScale = maxScale,
            DisplayField = displayField,
            TimeField = timeField,
            GlobalIdField = globalIdField,
            SupportsAttachments = supportsAttachments,
            AllowCreate = allowCreate,
            AllowUpdate = allowUpdate,
            AllowDelete = allowDelete,
        };
    }

    public async Task<ConsoleSetLayerMetadataResult> SetEditingAsync(
        ConsoleLayerEditingChange change,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(change);

        var hasService = !string.IsNullOrWhiteSpace(change.ServiceName);
        var hasExtendedSettings = change.HasDisplayChanges || change.HasTimeChanges;

        // Preserve the existing typed IHonuaAdminOperateClient path when only editing fields are sent.
        if (hasService && (!hasExtendedSettings || _httpClient is null))
        {
            var request = new HonuaAdminUpdateLayerMetadataRequest
            {
                Editing = new HonuaAdminLayerEditingPatch
                {
                    GlobalIdField = change.GlobalIdField,
                    SupportsAttachments = change.SupportsAttachments,
                    Create = change.AllowCreate,
                    Update = change.AllowUpdate,
                    Delete = change.AllowDelete,
                },
            };
            var result = await _client
                .UpdateServiceLayerMetadataAsync(new HonuaAdminServiceLayer(change.ServiceName, change.LayerId), request, cancellationToken)
                .ConfigureAwait(false);

            return result.Data is not null
                ? new ConsoleSetLayerMetadataResult
                {
                    Succeeded = true,
                    State = "Updated",
                    Detail = $"Saved the layer's editing policy for service '{change.ServiceName}' on honua-server.",
                }
                : new ConsoleSetLayerMetadataResult
                {
                    Succeeded = false,
                    State = result.Issue?.State ?? "Unavailable",
                    Detail = result.Issue?.Detail ?? "The Honua server did not accept the editing policy update.",
                };
        }

        if (_httpClient is null)
        {
            return new ConsoleSetLayerMetadataResult
            {
                Succeeded = false,
                State = "Unavailable",
                Detail = "A bound server HTTP client is required to save display and time settings.",
            };
        }

        if (hasService)
        {
            var path =
                $"/api/v1/admin/services/{Uri.EscapeDataString(change.ServiceName)}/layers/{change.LayerId.ToString(CultureInfo.InvariantCulture)}/metadata";
            var payload = new ExtendedLayerMetadataPutRequest
            {
                Editing = new EditingPatchDto
                {
                    GlobalIdField = change.GlobalIdField,
                    SupportsAttachments = change.SupportsAttachments,
                    Create = change.AllowCreate,
                    Update = change.AllowUpdate,
                    Delete = change.AllowDelete,
                },
                Display = change.HasDisplayChanges
                    ? new DisplayPatchDto
                    {
                        MinScale = change.ClearMinScale ? null : change.MinScale,
                        MaxScale = change.ClearMaxScale ? null : change.MaxScale,
                        ClearMinScale = change.ClearMinScale ? true : null,
                        ClearMaxScale = change.ClearMaxScale ? true : null,
                        DisplayField = change.ClearDisplayField ? string.Empty : change.DisplayField,
                    }
                    : null,
                TimeInfo = change.HasTimeChanges
                    ? new TimeInfoPatchDto
                    {
                        StartTimeField = change.ClearTimeField ? string.Empty : change.TimeField,
                    }
                    : null,
            };

            return await SendPutAsync(
                path,
                payload,
                $"Saved layer settings for service '{change.ServiceName}' on honua-server.",
                cancellationToken).ConfigureAwait(false);
        }
        else
        {
            var path = $"/api/v1/admin/metadata/layers/{change.LayerId.ToString(CultureInfo.InvariantCulture)}/display";
            var payload = new StorageLayerDisplayPutRequest
            {
                MinScale = change.ClearMinScale ? null : change.MinScale,
                MaxScale = change.ClearMaxScale ? null : change.MaxScale,
                ClearMinScale = change.ClearMinScale ? true : null,
                ClearMaxScale = change.ClearMaxScale ? true : null,
                DisplayField = change.ClearDisplayField ? string.Empty : change.DisplayField,
                TimeInfo = change.HasTimeChanges
                    ? new TimeInfoPatchDto
                    {
                        StartTimeField = change.ClearTimeField ? string.Empty : change.TimeField,
                    }
                    : null,
            };

            return await SendPutAsync(
                path,
                payload,
                "Saved layer display and time settings on honua-server.",
                cancellationToken).ConfigureAwait(false);
        }
    }

    public void Dispose()
    {
        if (_ownsHttpClient)
        {
            _httpClient?.Dispose();
        }
    }

    private async Task<JsonDocument?> TryGetJsonDataAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await _httpClient!.GetAsync(path, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            var content = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(content))
            {
                return null;
            }

            var doc = JsonDocument.Parse(content);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                doc.Dispose();
                return null;
            }

            if (doc.RootElement.TryGetProperty("data", out var dataElement)
                && dataElement.ValueKind == JsonValueKind.Object)
            {
                // Return a fresh document rooted at `data` so callers dispose cleanly.
                var dataDoc = JsonDocument.Parse(dataElement.GetRawText());
                doc.Dispose();
                return dataDoc;
            }

            return doc;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or IOException
            || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return null;
        }
    }

    private async Task<ConsoleSetLayerMetadataResult> SendPutAsync<TPayload>(
        string path,
        TPayload payload,
        string successDetail,
        CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Put, path)
            {
                Content = JsonContent.Create(payload, options: JsonOptions),
            };
            using var response = await _httpClient!.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (ConsoleWriteOutcome.IsUnverified(request))
            {
                return new ConsoleSetLayerMetadataResult
                {
                    Succeeded = false,
                    State = ConsoleWriteOutcome.UnverifiedState,
                    Detail = ConsoleWriteOutcome.UnverifiedDetail,
                };
            }

            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                return new ConsoleSetLayerMetadataResult
                {
                    Succeeded = true,
                    State = "Updated",
                    Detail = successDetail,
                };
            }

            var message = ExtractErrorMessage(body)
                ?? $"The Honua server rejected the settings update (HTTP {(int)response.StatusCode}).";
            var state = response.StatusCode switch
            {
                HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity => "Rejected",
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "Unauthorized",
                HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed or HttpStatusCode.NotImplemented => "Unsupported",
                _ => "Unavailable",
            };

            return new ConsoleSetLayerMetadataResult
            {
                Succeeded = false,
                State = state,
                Detail = message,
            };
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException
            || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return new ConsoleSetLayerMetadataResult
            {
                Succeeded = false,
                State = "Unavailable",
                Detail = "The Honua server could not be reached. Check that the server is running and try again.",
            };
        }
    }

    private static bool CanCreateServerBoundHttpClient(IServiceProvider serviceProvider) =>
        serviceProvider.GetService<IHonuaServerBoundClientFactory>() is not null
        || (serviceProvider.GetService<IConsoleEnvironmentProfileStore>() is not null
            && serviceProvider.GetService<IConsoleAccountSessionStore>() is not null);

    private static bool TryGetObject(JsonElement element, string name, out JsonElement value)
    {
        if (element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(name, out value)
            && value.ValueKind == JsonValueKind.Object)
        {
            return true;
        }

        value = default;
        return false;
    }

    private static bool? ReadNullableBool(JsonElement element, string name) =>
        element.TryGetProperty(name, out var prop) && prop.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? prop.GetBoolean()
            : null;

    private static double? ReadNullableDouble(JsonElement element, string name) =>
        element.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.Number && prop.TryGetDouble(out var number)
            ? number
            : null;

    private static string? ReadNullableString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;

    private static string? ExtractErrorMessage(string body)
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

            foreach (var key in new[] { "detail", "message", "title" })
            {
                if (doc.RootElement.TryGetProperty(key, out var prop)
                    && prop.ValueKind == JsonValueKind.String
                    && !string.IsNullOrWhiteSpace(prop.GetString()))
                {
                    return prop.GetString();
                }
            }
        }
        catch (JsonException)
        {
            // Ignore non-JSON error pages.
        }

        return null;
    }

    private sealed record ExtendedLayerMetadataPutRequest
    {
        public EditingPatchDto? Editing { get; init; }

        public DisplayPatchDto? Display { get; init; }

        public TimeInfoPatchDto? TimeInfo { get; init; }
    }

    private sealed record StorageLayerDisplayPutRequest
    {
        public double? MinScale { get; init; }

        public double? MaxScale { get; init; }

        public bool? ClearMinScale { get; init; }

        public bool? ClearMaxScale { get; init; }

        public string? DisplayField { get; init; }

        public TimeInfoPatchDto? TimeInfo { get; init; }
    }

    private sealed record EditingPatchDto
    {
        public string? GlobalIdField { get; init; }

        public bool? SupportsAttachments { get; init; }

        public bool? Create { get; init; }

        public bool? Update { get; init; }

        public bool? Delete { get; init; }
    }

    private sealed record DisplayPatchDto
    {
        public double? MinScale { get; init; }

        public double? MaxScale { get; init; }

        public bool? ClearMinScale { get; init; }

        public bool? ClearMaxScale { get; init; }

        public string? DisplayField { get; init; }
    }

    private sealed record TimeInfoPatchDto
    {
        public string? StartTimeField { get; init; }
    }
}
