using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

public sealed class HonuaServerCorsPolicyOperation : IConsoleCorsPolicyOperation, IDisposable
{
    private const string CorsPath = "/api/v1/admin/security/cors";

    private readonly HttpClient _http;
    private readonly string? _adminApiKey;
    private bool _ownsHttp;

    public HonuaServerCorsPolicyOperation(HttpClient http, string? adminApiKey = null)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _adminApiKey = HonuaServerAdminSettingsHttp.NormalizeApiKey(adminApiKey);
    }

    internal static HonuaServerCorsPolicyOperation CreateOwned(HttpClient http, string? adminApiKey = null) =>
        new(http, adminApiKey) { _ownsHttp = true };

    public async Task<ConsoleCorsPolicy> GetCorsPolicyAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var request = CreateRequest(HttpMethod.Get, CorsPath);
            using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (HonuaServerAdminSettingsHttp.IsUnsupported(response.StatusCode))
            {
                return ConsoleCorsPolicy.Unbound(
                    "Runtime CORS origin management is not available on this server version.");
            }

            if (!response.IsSuccessStatusCode)
            {
                var detail = await HonuaServerAdminSettingsHttp.ReadErrorDetailAsync(response, cancellationToken).ConfigureAwait(false);
                return ConsoleCorsPolicy.Unavailable(detail);
            }

            var envelope = await response.Content.ReadFromJsonAsync<HonuaServerAdminSettingsHttp.ApiEnvelope<CorsPolicyDto>>(HonuaServerAdminSettingsHttp.JsonOptions, cancellationToken).ConfigureAwait(false);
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

    private HttpRequestMessage BuildCorsUpdateRequest(ConsoleCorsPolicyUpdate update)
    {
        var request = CreateRequest(HttpMethod.Put, CorsPath);
        request.Content = JsonContent.Create(new CorsPolicyUpdateDto
        {
            AllowedOrigins = update.AllowedOrigins,
            AllowCredentials = update.AllowCredentials,
            PreflightMaxAgeMinutes = update.PreflightMaxAgeMinutes
        }, options: HonuaServerAdminSettingsHttp.JsonOptions);
        return request;
    }

    private static async Task<ConsoleCorsPolicySaveResult> ReadCorsSaveResponseAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (await HonuaServerAdminSettingsHttp.TryReadSaveFailureAsync(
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

        var envelope = await response.Content.ReadFromJsonAsync<HonuaServerAdminSettingsHttp.ApiEnvelope<CorsPolicyDto>>(HonuaServerAdminSettingsHttp.JsonOptions, cancellationToken).ConfigureAwait(false);
        return new()
        {
            Succeeded = true,
            State = "Saved",
            Detail = "CORS allowed origins were updated and take effect immediately without restarting the server.",
            Policy = envelope?.Data is { } data ? MapCorsPolicy(data) : null
        };
    }

    private HttpRequestMessage CreateRequest(HttpMethod method, string relativePath) =>
        HonuaServerAdminSettingsHttp.CreateRequest(_http, _adminApiKey, method, relativePath);

    private static ConsoleCorsPolicy MapCorsPolicy(CorsPolicyDto dto) => new()
    {
        Bound = true,
        Supported = true,
        AllowedOrigins = (dto.AllowedOrigins ?? [])
            .Where(origin => !string.IsNullOrWhiteSpace(origin))
            .Select(origin => origin.Trim())
            .ToArray(),
        AllowCredentials = dto.AllowCredentials,
        PreflightMaxAgeMinutes = Math.Max(0, dto.PreflightMaxAgeMinutes),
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
