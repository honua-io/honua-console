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
        ConsoleLayerSettingsAddress address,
        CancellationToken cancellationToken = default)
    {
        if (_httpClient is null)
        {
            return ConsoleLayerSettingsSnapshot.Unavailable(
                "Current settings cannot be read without a bound server HTTP client.");
        }

        ArgumentNullException.ThrowIfNull(address);
        var builder = new SettingsSnapshotBuilder(address);
        if (address.HasService)
        {
            await HydrateFromServiceMetadataAsync(builder, cancellationToken).ConfigureAwait(false);
        }

        if (!builder.DisplayHydrated)
        {
            await HydrateFromStorageDisplayAsync(builder, cancellationToken).ConfigureAwait(false);
        }

        return builder.Build();
    }

    public Task<ConsoleSetLayerMetadataResult> SetEditingAsync(
        ConsoleLayerEditingChange change,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(change);

        var hasService = change.HasService;
        var hasExtendedSettings = change.HasDisplayChanges || change.HasTimeChanges;

        if (hasService && (!hasExtendedSettings || _httpClient is null))
        {
            return SetLegacyEditingAsync(change, cancellationToken);
        }

        if (!hasService && change.StorageLayerId is null)
        {
            return Task.FromResult(new ConsoleSetLayerMetadataResult
            {
                Succeeded = false,
                State = "Rejected",
                Detail = "This layer has neither a position in a FeatureServer service nor a storage id to save settings against.",
            });
        }

        if (_httpClient is null)
        {
            return Task.FromResult(new ConsoleSetLayerMetadataResult
            {
                Succeeded = false,
                State = "Unavailable",
                Detail = "A bound server HTTP client is required to save display and time settings.",
            });
        }

        var command = hasService
            ? BuildServiceLayerPutCommand(change)
            : BuildStorageDisplayPutCommand(change);

        return SendPutAsync(command, cancellationToken);
    }

    public void Dispose()
    {
        if (_ownsHttpClient)
        {
            _httpClient?.Dispose();
        }
    }

    private async Task HydrateFromServiceMetadataAsync(SettingsSnapshotBuilder builder, CancellationToken cancellationToken)
    {
        var path =
            $"/api/v1/admin/services/{Uri.EscapeDataString(builder.Address.ServiceName!)}/layers/{builder.Address.ServiceLayerIndex}/metadata";
        using var doc = await TryGetJsonDataAsync(path, cancellationToken).ConfigureAwait(false);
        if (doc is null) return;

        var root = doc.RootElement;
        if (FindObjectProperty(root, "editingPolicy") is { } policy)
        {
            builder.ApplyEditingPolicy(policy);
        }

        if (FindObjectProperty(root, "display") is { } display)
        {
            builder.ApplyDisplay(display);
        }

        if (FindObjectProperty(root, "timeInfo") is { } timeInfo)
        {
            builder.ApplyTimeInfo(timeInfo);
        }
    }

    private async Task HydrateFromStorageDisplayAsync(SettingsSnapshotBuilder builder, CancellationToken cancellationToken)
    {
        var path = $"/api/v1/admin/metadata/layers/{builder.Address.StorageLayerId.ToString(CultureInfo.InvariantCulture)}/display";
        using var doc = await TryGetJsonDataAsync(path, cancellationToken).ConfigureAwait(false);
        if (doc is null) return;

        var root = doc.RootElement;
        var displaySource = FindObjectProperty(root, "display") ?? root;
        builder.ApplyDisplay(displaySource);

        if (!builder.TimeHydrated && FindObjectProperty(root, "timeInfo") is { } timeInfo)
        {
            builder.ApplyTimeInfo(timeInfo);
        }
    }

    private async Task<ConsoleSetLayerMetadataResult> SetLegacyEditingAsync(
        ConsoleLayerEditingChange change,
        CancellationToken cancellationToken)
    {
        var request = new HonuaAdminUpdateLayerMetadataRequest
        {
            Editing = !change.HasEditingChanges ? null : new HonuaAdminLayerEditingPatch
            {
                GlobalIdField = change.GlobalIdField,
                SupportsAttachments = change.SupportsAttachments,
                Create = change.AllowCreate,
                Update = change.AllowUpdate,
                Delete = change.AllowDelete,
            },
        };
        var result = await _client
            .UpdateServiceLayerMetadataAsync(new HonuaAdminServiceLayer(change.ServiceName, change.ServiceLayerIndex!.Value), request, cancellationToken)
            .ConfigureAwait(false);

        var issue = result.Issue?.AsWriteOutcome();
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
                State = issue?.State ?? "Unavailable",
                Detail = issue?.Detail ?? "The Honua server did not accept the editing policy update.",
            };
    }

    private static LayerPutCommand BuildServiceLayerPutCommand(ConsoleLayerEditingChange change)
    {
        var path =
            $"/api/v1/admin/services/{Uri.EscapeDataString(change.ServiceName)}/layers/{change.ServiceLayerIndex}/metadata";
        var payload = new ExtendedLayerMetadataPutRequest
        {
            Editing = !change.HasEditingChanges ? null : new EditingPatchDto
            {
                GlobalIdField = change.GlobalIdField,
                SupportsAttachments = change.SupportsAttachments,
                Create = change.AllowCreate,
                Update = change.AllowUpdate,
                Delete = change.AllowDelete,
            },
            Display = change.HasDisplayChanges ? BuildDisplayPatch(change) : null,
            TimeInfo = change.HasTimeChanges ? BuildTimePatch(change) : null,
        };
        return new LayerPutCommand(path, payload, $"Saved layer settings for service '{change.ServiceName}' on honua-server.")
        {
            DisplayRequested = change.HasDisplayChanges,
        };
    }

    private static LayerPutCommand BuildStorageDisplayPutCommand(ConsoleLayerEditingChange change)
    {
        var path = $"/api/v1/admin/metadata/layers/{change.StorageLayerId?.ToString(CultureInfo.InvariantCulture)}/display";
        var payload = new StorageLayerDisplayPutRequest
        {
            MinScale = change.ClearMinScale ? null : change.MinScale,
            MaxScale = change.ClearMaxScale ? null : change.MaxScale,
            ClearMinScale = change.ClearMinScale ? true : null,
            ClearMaxScale = change.ClearMaxScale ? true : null,
            DisplayField = change.ClearDisplayField ? string.Empty : change.DisplayField,
            TimeInfo = change.HasTimeChanges ? BuildTimePatch(change) : null,
        };
        return new LayerPutCommand(path, payload, "Saved layer display and time settings on honua-server.");
    }

    private static DisplayPatchDto BuildDisplayPatch(ConsoleLayerEditingChange change) => new()
    {
        MinScale = change.ClearMinScale ? null : change.MinScale,
        MaxScale = change.ClearMaxScale ? null : change.MaxScale,
        ClearMinScale = change.ClearMinScale ? true : null,
        ClearMaxScale = change.ClearMaxScale ? true : null,
        DisplayField = change.ClearDisplayField ? string.Empty : change.DisplayField,
    };

    private static TimeInfoPatchDto BuildTimePatch(ConsoleLayerEditingChange change) => new()
    {
        StartTimeField = change.ClearTimeField ? string.Empty : change.TimeField,
        EndTimeField = change.EndTimeField,
        TrackIdField = change.TrackIdField,
    };

    private async Task<JsonDocument?> TryGetJsonDataAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            var uri = HttpAdminAccessClient.ResolveEndpointUri(_httpClient!.BaseAddress, path);
            using var response = await _httpClient.GetAsync(uri, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;

            var content = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return string.IsNullOrWhiteSpace(content) ? null : UnwrapJsonDocument(content);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or IOException
            || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return null;
        }
    }

    private static JsonDocument? UnwrapJsonDocument(string content)
    {
        var doc = JsonDocument.Parse(content);
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
        {
            doc.Dispose();
            return null;
        }

        if (doc.RootElement.TryGetProperty("data", out var dataElement)
            && dataElement.ValueKind == JsonValueKind.Object)
        {
            var dataDoc = JsonDocument.Parse(dataElement.GetRawText());
            doc.Dispose();
            return dataDoc;
        }

        return doc;
    }

    private async Task<ConsoleSetLayerMetadataResult> SendPutAsync(
        LayerPutCommand command,
        CancellationToken cancellationToken)
    {
        var uri = HttpAdminAccessClient.ResolveEndpointUri(_httpClient!.BaseAddress, command.Path);
        using var request = new HttpRequestMessage(HttpMethod.Put, uri)
        {
            Content = JsonContent.Create(command.Payload, options: JsonOptions),
        };
        try
        {
            using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (ConsoleWriteOutcome.IsUnverified(request))
            {
                return Unverified();
            }

            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return MapPutResponse(command, response.StatusCode, body);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException
            || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return ConsoleWriteOutcome.IsNotSent(request)
                ? new() { Succeeded = false, State = "Unavailable", Detail = ConsoleWriteOutcome.NotSentDetail(ex) }
                : Unverified();
        }
    }

    private static ConsoleSetLayerMetadataResult Unverified() => new()
    {
        Succeeded = false,
        State = ConsoleWriteOutcome.UnverifiedState,
        Detail = ConsoleWriteOutcome.UnverifiedDetail,
    };

    private static ConsoleSetLayerMetadataResult MapPutResponse(
        LayerPutCommand command,
        HttpStatusCode statusCode,
        string body)
    {
        if ((int)statusCode is < 200 or > 299)
        {
            return MapPutFailure(statusCode, body);
        }

        if (!IsJsonObject(body)) return Unverified();
        if (ReportsFailure(body))
        {
            return new ConsoleSetLayerMetadataResult
            {
                Succeeded = false,
                State = "Rejected",
                Detail = ExtractErrorMessage(body) ?? "The Honua server reported that the settings update failed.",
            };
        }

        if (command.DisplayRequested && !HasDisplayConfirmation(body))
        {
            return new ConsoleSetLayerMetadataResult
            {
                Succeeded = false,
                State = "Unsupported",
                Detail = "The Honua server did not confirm display settings (scale range and display field).",
            };
        }

        return new ConsoleSetLayerMetadataResult { Succeeded = true, State = "Updated", Detail = command.SuccessDetail };
    }

    private static ConsoleSetLayerMetadataResult MapPutFailure(HttpStatusCode statusCode, string body)
    {
        if (statusCode is HttpStatusCode.RequestTimeout or HttpStatusCode.BadGateway or HttpStatusCode.GatewayTimeout) return Unverified();

        var message = ExtractErrorMessage(body)
            ?? $"The Honua server rejected the settings update (HTTP {(int)statusCode}).";
        var state = statusCode switch
        {
            HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity => "Rejected",
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "Unauthorized",
            HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed or HttpStatusCode.NotImplemented => "Unsupported",
            _ => "Unavailable",
        };
        return new ConsoleSetLayerMetadataResult { Succeeded = false, State = state, Detail = message };
    }

    private static bool CanCreateServerBoundHttpClient(IServiceProvider serviceProvider) =>
        serviceProvider.GetService<IHonuaServerBoundClientFactory>() is not null
        || (serviceProvider.GetService<IConsoleEnvironmentProfileStore>() is not null
            && serviceProvider.GetService<IConsoleAccountSessionStore>() is not null);

    private static JsonElement? FindObjectProperty(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.Object
            ? value
            : null;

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
        if (string.IsNullOrWhiteSpace(body)) return null;
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
            foreach (var key in new[] { "detail", "message", "title" })
            {
                if (ReadNullableString(doc.RootElement, key) is { } message && !string.IsNullOrWhiteSpace(message))
                {
                    return message;
                }
            }
        }
        catch (JsonException)
        {
        }

        return null;
    }

    private static bool ReportsFailure(string body)
    {
        using var document = JsonDocument.Parse(body);
        return ReadNullableBool(document.RootElement, "success") == false;
    }

    private static bool IsJsonObject(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            return document.RootElement.ValueKind == JsonValueKind.Object;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool HasDisplayConfirmation(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return false;
        try
        {
            using var doc = UnwrapJsonDocument(body);
            return doc is not null && FindObjectProperty(doc.RootElement, "display") is not null;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private sealed record LayerPutCommand(string Path, object Payload, string SuccessDetail)
    {
        public bool DisplayRequested { get; init; }
    }

    private sealed class SettingsSnapshotBuilder(ConsoleLayerSettingsAddress address)
    {
        public ConsoleLayerSettingsAddress Address { get; } = address;
        public bool EditingHydrated { get; private set; }
        public bool DisplayHydrated { get; private set; }
        public bool TimeHydrated { get; private set; }
        public double? MinScale { get; private set; }
        public double? MaxScale { get; private set; }
        public string? DisplayField { get; private set; }
        public string? TimeField { get; private set; }
        public string? EndTimeField { get; private set; }
        public string? TrackIdField { get; private set; }
        public string? GlobalIdField { get; private set; }
        public bool? SupportsAttachments { get; private set; }
        public bool? AllowCreate { get; private set; }
        public bool? AllowUpdate { get; private set; }
        public bool? AllowDelete { get; private set; }

        public void ApplyEditingPolicy(JsonElement policy)
        {
            EditingHydrated = true;
            AllowCreate = ReadNullableBool(policy, "allowCreate");
            AllowUpdate = ReadNullableBool(policy, "allowUpdate");
            AllowDelete = ReadNullableBool(policy, "allowDelete");
            SupportsAttachments = ReadNullableBool(policy, "supportsAttachments");
            GlobalIdField = ReadNullableString(policy, "globalIdField");
        }

        public void ApplyDisplay(JsonElement display)
        {
            DisplayHydrated = true;
            MinScale = ReadNullableDouble(display, "minScale");
            MaxScale = ReadNullableDouble(display, "maxScale");
            DisplayField = ReadNullableString(display, "displayField");
        }

        public void ApplyTimeInfo(JsonElement timeInfo)
        {
            TimeHydrated = true;
            TimeField = ReadNullableString(timeInfo, "startTimeField")
                ?? ReadNullableString(timeInfo, "timeField");
            EndTimeField = ReadNullableString(timeInfo, "endTimeField");
            TrackIdField = ReadNullableString(timeInfo, "trackIdField");
        }

        public ConsoleLayerSettingsSnapshot Build() =>
            !EditingHydrated && !DisplayHydrated
                ? ConsoleLayerSettingsSnapshot.Unavailable("This server did not return hydrated layer settings.")
                : new ConsoleLayerSettingsSnapshot
                {
                    Hydrated = true,
                    EditingHydrated = EditingHydrated,
                    DisplayHydrated = DisplayHydrated,
                    LayerId = Address.StorageLayerId,
                    ServiceName = Address.ServiceName,
                    MinScale = MinScale,
                    MaxScale = MaxScale,
                    DisplayField = DisplayField,
                    TimeField = TimeField,
                    EndTimeField = EndTimeField,
                    TrackIdField = TrackIdField,
                    GlobalIdField = GlobalIdField,
                    SupportsAttachments = SupportsAttachments,
                    AllowCreate = AllowCreate,
                    AllowUpdate = AllowUpdate,
                    AllowDelete = AllowDelete,
                };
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
        public string? EndTimeField { get; init; }
        public string? TrackIdField { get; init; }
    }
}
