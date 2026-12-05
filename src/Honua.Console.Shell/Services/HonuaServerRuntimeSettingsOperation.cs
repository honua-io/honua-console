using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

public sealed class HonuaServerRuntimeSettingsOperation : IConsoleServerRuntimeSettingsOperation, IDisposable
{
    private const string ApiKeyHeader = "X-API-Key";
    private const string RuntimeSettingsPath = "/api/v1/admin/settings/runtime";
    private const string CorsPath = "/api/v1/admin/security/cors";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly HttpClient _http;
    private readonly string? _adminApiKey;
    private bool _ownsHttp;

    public HonuaServerRuntimeSettingsOperation(HttpClient http, string? adminApiKey = null)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _adminApiKey = string.IsNullOrWhiteSpace(adminApiKey) ? null : adminApiKey.Trim();
    }

    internal static HonuaServerRuntimeSettingsOperation CreateOwned(HttpClient http, string? adminApiKey = null) =>
        new(http, adminApiKey) { _ownsHttp = true };

    public async Task<ConsoleServerRuntimeSettings> GetRuntimeSettingsAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var request = CreateRequest(HttpMethod.Get, RuntimeSettingsPath);
            using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (IsUnsupported(response.StatusCode))
            {
                return ConsoleServerRuntimeSettings.Unbound(
                    "Editable runtime server settings are not available on this server version. Review the read-only server info below.");
            }

            if (!response.IsSuccessStatusCode)
            {
                var detail = await ReadErrorDetailAsync(response, cancellationToken).ConfigureAwait(false);
                return ConsoleServerRuntimeSettings.Unavailable(detail);
            }

            var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<RuntimeSettingsDto>>(JsonOptions, cancellationToken).ConfigureAwait(false);
            return envelope?.Data is { } data
                ? MapRuntimeSettings(data)
                : ConsoleServerRuntimeSettings.Unavailable("The server returned an empty runtime settings payload.");
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException)
        {
            return ConsoleServerRuntimeSettings.Unavailable("Could not reach the server to read runtime settings.");
        }
    }

    public async Task<ConsoleServerRuntimeSettingsSaveResult> SaveRuntimeSettingsAsync(
        ConsoleServerRuntimeSettingsUpdate update,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);
        try
        {
            using var request = BuildRuntimeUpdateRequest(update);
            using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            return await ReadRuntimeSaveResponseAsync(response, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException)
        {
            return new()
            {
                Succeeded = false,
                State = "Unavailable",
                Detail = "Could not save runtime server settings. Check server connectivity and retry."
            };
        }
    }

    public async Task<ConsoleCorsPolicy> GetCorsPolicyAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var request = CreateRequest(HttpMethod.Get, CorsPath);
            using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (IsUnsupported(response.StatusCode))
            {
                return ConsoleCorsPolicy.Unbound(
                    "Runtime CORS origin management is not available on this server version.");
            }

            if (!response.IsSuccessStatusCode)
            {
                var detail = await ReadErrorDetailAsync(response, cancellationToken).ConfigureAwait(false);
                return ConsoleCorsPolicy.Unavailable(detail);
            }

            var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<CorsPolicyDto>>(JsonOptions, cancellationToken).ConfigureAwait(false);
            return envelope?.Data is { } data
                ? MapCorsPolicy(data)
                : ConsoleCorsPolicy.Unavailable("The server returned an empty CORS policy payload.");
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException)
        {
            return ConsoleCorsPolicy.Unavailable("Could not reach the server to read CORS origins.");
        }
    }

    public async Task<ConsoleCorsPolicySaveResult> SaveCorsPolicyAsync(
        ConsoleCorsPolicyUpdate update,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);
        try
        {
            using var request = BuildCorsUpdateRequest(update);
            using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            return await ReadCorsSaveResponseAsync(response, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException)
        {
            return new()
            {
                Succeeded = false,
                State = "Unavailable",
                Detail = "Could not save CORS origins. Check server connectivity and retry."
            };
        }
    }

    private HttpRequestMessage BuildRuntimeUpdateRequest(ConsoleServerRuntimeSettingsUpdate update)
    {
        var request = CreateRequest(HttpMethod.Put, RuntimeSettingsPath);
        request.Content = JsonContent.Create(new RuntimeSettingsUpdateDto
        {
            PublicCatalogEnabled = update.PublicCatalogEnabled,
            DefaultMaxRecordCount = update.DefaultMaxRecordCount,
            DefaultBasemapUrl = update.DefaultBasemapUrl,
            MapboxToken = update.ClearMapboxToken ? string.Empty : update.MapboxToken,
            ClearMapboxToken = update.ClearMapboxToken ? true : null
        }, options: JsonOptions);
        return request;
    }

    private static async Task<ConsoleServerRuntimeSettingsSaveResult> ReadRuntimeSaveResponseAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (await TryReadSaveFailureAsync(
            response,
            "This server version does not support editing runtime settings from the Console.",
            cancellationToken).ConfigureAwait(false) is { } failure)
        {
            return new()
            {
                Succeeded = false,
                Unsupported = failure.Unsupported,
                State = failure.State,
                Detail = failure.Detail
            };
        }

        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<RuntimeSettingsDto>>(JsonOptions, cancellationToken).ConfigureAwait(false);
        return new()
        {
            Succeeded = true,
            State = "Saved",
            Detail = "Runtime server settings were updated and take effect immediately.",
            Settings = envelope?.Data is { } data ? MapRuntimeSettings(data) : null
        };
    }

    private HttpRequestMessage BuildCorsUpdateRequest(ConsoleCorsPolicyUpdate update)
    {
        var request = CreateRequest(HttpMethod.Put, CorsPath);
        request.Content = JsonContent.Create(new CorsPolicyUpdateDto
        {
            AllowedOrigins = update.AllowedOrigins,
            AllowCredentials = update.AllowCredentials,
            PreflightMaxAgeMinutes = update.PreflightMaxAgeMinutes
        }, options: JsonOptions);
        return request;
    }

    private static async Task<ConsoleCorsPolicySaveResult> ReadCorsSaveResponseAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (await TryReadSaveFailureAsync(
            response,
            "This server version does not support runtime CORS management.",
            cancellationToken).ConfigureAwait(false) is { } failure)
        {
            return new()
            {
                Succeeded = false,
                Unsupported = failure.Unsupported,
                State = failure.State,
                Detail = failure.Detail
            };
        }

        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<CorsPolicyDto>>(JsonOptions, cancellationToken).ConfigureAwait(false);
        return new()
        {
            Succeeded = true,
            State = "Saved",
            Detail = "CORS allowed origins were updated and take effect immediately without restarting the server.",
            Policy = envelope?.Data is { } data ? MapCorsPolicy(data) : null
        };
    }

    private static async Task<SaveFailure?> TryReadSaveFailureAsync(
        HttpResponseMessage response,
        string unsupportedDetail,
        CancellationToken cancellationToken)
    {
        if (IsUnsupported(response.StatusCode))
        {
            return new SaveFailure { Unsupported = true, State = "Unsupported", Detail = unsupportedDetail };
        }

        if (response.IsSuccessStatusCode)
        {
            return null;
        }

        var detail = await ReadErrorDetailAsync(response, cancellationToken).ConfigureAwait(false);
        return new SaveFailure
        {
            State = response.StatusCode == HttpStatusCode.Forbidden ? "Forbidden" : "Rejected",
            Detail = detail
        };
    }

    private sealed record SaveFailure
    {
        public bool Unsupported { get; init; }
        public string State { get; init; } = string.Empty;
        public string Detail { get; init; } = string.Empty;
    }

    private HttpRequestMessage CreateRequest(HttpMethod method, string relativePath)
    {
        var request = new HttpRequestMessage(method, HttpAdminAccessClient.ResolveEndpointUri(_http.BaseAddress, relativePath));
        if (_adminApiKey is not null)
        {
            request.Headers.TryAddWithoutValidation(ApiKeyHeader, _adminApiKey);
        }

        return request;
    }

    private static bool IsUnsupported(HttpStatusCode statusCode) =>
        statusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed or HttpStatusCode.NotImplemented;

    private static async Task<string> ReadErrorDetailAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(text))
            {
                using var doc = JsonDocument.Parse(text);
                if (doc.RootElement.TryGetProperty("detail", out var detailProp) && detailProp.ValueKind == JsonValueKind.String)
                {
                    return detailProp.GetString()!;
                }

                if (doc.RootElement.TryGetProperty("message", out var msgProp) && msgProp.ValueKind == JsonValueKind.String)
                {
                    return msgProp.GetString()!;
                }

                if (doc.RootElement.TryGetProperty("title", out var titleProp) && titleProp.ValueKind == JsonValueKind.String)
                {
                    return titleProp.GetString()!;
                }
            }
        }
        catch (JsonException)
        {
            // Fall back to HTTP status.
        }

        return $"Request failed with HTTP {(int)response.StatusCode}.";
    }

    private static ConsoleServerRuntimeSettings MapRuntimeSettings(RuntimeSettingsDto dto) => new()
    {
        Bound = true,
        Supported = true,
        PublicCatalogEnabled = dto.PublicCatalogEnabled,
        DefaultMaxRecordCount = dto.DefaultMaxRecordCount > 0 ? dto.DefaultMaxRecordCount : 1000,
        DefaultBasemapUrl = dto.DefaultBasemapUrl,
        MapboxToken = dto.MapboxToken,
        HasMapboxToken = dto.HasMapboxToken,
        Source = string.IsNullOrWhiteSpace(dto.Source) ? "configuration" : dto.Source,
        UpdatedAt = dto.UpdatedAt,
        UpdatedBy = dto.UpdatedBy
    };

    private static ConsoleCorsPolicy MapCorsPolicy(CorsPolicyDto dto) => new()
    {
        Bound = true,
        Supported = true,
        AllowedOrigins = (dto.AllowedOrigins ?? [])
            .Where(origin => !string.IsNullOrWhiteSpace(origin))
            .Select(origin => origin.Trim())
            .ToArray(),
        AllowCredentials = dto.AllowCredentials,
        PreflightMaxAgeMinutes = dto.PreflightMaxAgeMinutes > 0 ? dto.PreflightMaxAgeMinutes : 10,
        Source = string.IsNullOrWhiteSpace(dto.Source) ? "configuration" : dto.Source,
        UpdatedAt = dto.UpdatedAt,
        UpdatedBy = dto.UpdatedBy
    };

    public void Dispose()
    {
        if (_ownsHttp)
        {
            _http.Dispose();
        }
    }

    private sealed class ApiEnvelope<T>
    {
        public bool Success { get; set; }
        public T? Data { get; set; }
    }

    private sealed class RuntimeSettingsDto
    {
        public bool PublicCatalogEnabled { get; set; } = true;
        public int DefaultMaxRecordCount { get; set; } = 1000;
        public string? DefaultBasemapUrl { get; set; }
        public string? MapboxToken { get; set; }
        public bool HasMapboxToken { get; set; }
        public string? Source { get; set; }
        public DateTimeOffset? UpdatedAt { get; set; }
        public string? UpdatedBy { get; set; }
    }

    private sealed class RuntimeSettingsUpdateDto
    {
        public bool? PublicCatalogEnabled { get; set; }
        public int? DefaultMaxRecordCount { get; set; }
        public string? DefaultBasemapUrl { get; set; }
        public string? MapboxToken { get; set; }
        public bool? ClearMapboxToken { get; set; }
    }

    private sealed class CorsPolicyDto
    {
        public List<string>? AllowedOrigins { get; set; }
        public bool AllowCredentials { get; set; }
        public int PreflightMaxAgeMinutes { get; set; } = 10;
        public string? Source { get; set; }
        public DateTimeOffset? UpdatedAt { get; set; }
        public string? UpdatedBy { get; set; }
    }

    private sealed class CorsPolicyUpdateDto
    {
        public IReadOnlyList<string> AllowedOrigins { get; set; } = [];
        public bool? AllowCredentials { get; set; }
        public int? PreflightMaxAgeMinutes { get; set; }
    }
}
