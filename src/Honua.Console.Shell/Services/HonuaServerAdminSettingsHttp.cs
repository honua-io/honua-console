using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Honua.Console.Shell.Services;

internal static class HonuaServerAdminSettingsHttp
{
    private const string ApiKeyHeader = "X-API-Key";

    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static string? NormalizeApiKey(string? adminApiKey) =>
        string.IsNullOrWhiteSpace(adminApiKey) ? null : adminApiKey.Trim();

    public static HttpRequestMessage CreateRequest(HttpClient http, string? adminApiKey, HttpMethod method, string relativePath)
    {
        var request = new HttpRequestMessage(method, HttpAdminAccessClient.ResolveEndpointUri(http.BaseAddress, relativePath));
        if (adminApiKey is not null)
        {
            request.Headers.TryAddWithoutValidation(ApiKeyHeader, adminApiKey);
        }

        return request;
    }

    public static bool IsUnsupported(HttpStatusCode statusCode) =>
        statusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed or HttpStatusCode.NotImplemented;

    public static async Task<SettingsSaveFailure?> TryReadSaveFailureAsync(
        HttpResponseMessage response,
        string unsupportedDetail,
        CancellationToken cancellationToken)
    {
        if (IsUnsupported(response.StatusCode))
        {
            return new SettingsSaveFailure { Unsupported = true, State = "Unsupported", Detail = unsupportedDetail };
        }

        if (response.IsSuccessStatusCode)
        {
            return null;
        }

        var detail = await ReadErrorDetailAsync(response, cancellationToken).ConfigureAwait(false);
        return new SettingsSaveFailure
        {
            State = response.StatusCode == HttpStatusCode.Forbidden ? "Forbidden" : "Rejected",
            Detail = detail
        };
    }

    public static async Task<string> ReadErrorDetailAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(text))
            {
                using var doc = JsonDocument.Parse(text);
                foreach (var name in (string[])["detail", "message", "title"])
                {
                    if (doc.RootElement.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String)
                    {
                        return property.GetString()!;
                    }
                }
            }
        }
        catch (JsonException)
        {
            // Fall back to HTTP status.
        }

        return $"Request failed with HTTP {(int)response.StatusCode}.";
    }

    internal sealed record SettingsSaveFailure
    {
        public bool Unsupported { get; init; }
        public string State { get; init; } = string.Empty;
        public string Detail { get; init; } = string.Empty;
    }

    internal sealed class ApiEnvelope<T>
    {
        public bool Success { get; set; }
        public T? Data { get; set; }
    }
}
