using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

public sealed class HonuaServerSettingsOperation : IConsoleServerSettingsOperation, IDisposable
{
    private const string SettingsPath = "/api/v1/admin/server/settings";

    private readonly AdminSettingsEndpoint _endpoint;
    private bool _ownsHttp;

    public HonuaServerSettingsOperation(HttpClient http, string? adminApiKey = null)
    {
        _endpoint = AdminSettingsEndpoint.For(http, adminApiKey);
    }

    internal static HonuaServerSettingsOperation CreateOwned(HttpClient http, string? adminApiKey = null) =>
        new(http, adminApiKey) { _ownsHttp = true };

    public async Task<ConsoleServerSettings> GetServerSettingsAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var request = _endpoint.CreateRequest(HttpMethod.Get, SettingsPath);
            using var response = await _endpoint.Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (HonuaServerAdminSettingsHttp.IsUnsupported(response.StatusCode))
            {
                return ConsoleServerSettings.Unbound("Runtime server defaults are not available on this server version.");
            }

            if (!response.IsSuccessStatusCode)
            {
                var detail = await HonuaServerAdminSettingsHttp.ReadErrorDetailAsync(response, cancellationToken).ConfigureAwait(false);
                return ConsoleServerSettings.Unavailable(detail);
            }

            return await ReadSettingsAsync(response, cancellationToken).ConfigureAwait(false)
                ?? ConsoleServerSettings.Unavailable("The server returned an empty settings payload.");
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException)
        {
            return ConsoleServerSettings.Unavailable("Could not reach the server to read server defaults.");
        }
    }

    public async Task<ConsoleServerSettingsSaveResult> SaveServerSettingsAsync(
        ConsoleServerSettingsUpdate update,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);
        try
        {
            using var request = _endpoint.CreateRequest(HttpMethod.Put, SettingsPath);
            request.Content = JsonContent.Create(update, options: HonuaServerAdminSettingsHttp.JsonOptions);
            using var response = await _endpoint.Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (await HonuaServerAdminSettingsHttp.TryReadSaveFailureAsync(
                response,
                "This server version does not support runtime server defaults.",
                cancellationToken).ConfigureAwait(false) is { } failure)
            {
                return new() { Succeeded = false, Unsupported = failure.Unsupported, State = failure.State, Detail = failure.Detail };
            }

            return new()
            {
                Succeeded = true,
                State = "Saved",
                Detail = "Server defaults were updated and take effect immediately without restarting the server.",
                Settings = await ReadSavedSettingsAsync(response, cancellationToken).ConfigureAwait(false)
            };
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException)
        {
            return new()
            {
                Succeeded = false,
                State = "Unavailable",
                Detail = "Could not save server defaults. Check server connectivity and retry."
            };
        }
    }

    // A save that answers without a body still succeeded; the panel then reads the settings again.
    private static async Task<ConsoleServerSettings?> ReadSavedSettingsAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        var envelope = JsonSerializer.Deserialize<HonuaServerAdminSettingsHttp.ApiEnvelope<ServerSettingsDto>>(body, HonuaServerAdminSettingsHttp.JsonOptions);
        return envelope?.Data is { } data ? Map(data) : null;
    }

    private static async Task<ConsoleServerSettings?> ReadSettingsAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var envelope = await response.Content
            .ReadFromJsonAsync<HonuaServerAdminSettingsHttp.ApiEnvelope<ServerSettingsDto>>(HonuaServerAdminSettingsHttp.JsonOptions, cancellationToken)
            .ConfigureAwait(false);
        return envelope?.Data is { } data ? Map(data) : null;
    }

    private static ConsoleServerSettings Map(ServerSettingsDto dto) => new()
    {
        Bound = true,
        Supported = true,
        PublicCatalogEnabled = dto.PublicCatalogEnabled,
        DefaultMaxRecordCount = dto.DefaultMaxRecordCount,
        MaxRecordCountLimit = dto.MaxRecordCountLimit,
        DefaultBasemapUrl = dto.DefaultBasemapUrl,
        BasemapTokenConfigured = dto.BasemapTokenConfigured,
        Source = string.IsNullOrWhiteSpace(dto.Source) ? "configuration" : dto.Source,
        UpdatedAt = dto.UpdatedAt,
        UpdatedBy = dto.UpdatedBy
    };

    public void Dispose()
    {
        if (_ownsHttp)
        {
            _endpoint.Http.Dispose();
        }
    }

    private sealed class ServerSettingsDto
    {
        public bool PublicCatalogEnabled { get; set; } = true;
        public int DefaultMaxRecordCount { get; set; }
        public int MaxRecordCountLimit { get; set; }
        public string? DefaultBasemapUrl { get; set; }
        public bool BasemapTokenConfigured { get; set; }
        public string? Source { get; set; }
        public DateTimeOffset? UpdatedAt { get; set; }
        public string? UpdatedBy { get; set; }
    }
}
