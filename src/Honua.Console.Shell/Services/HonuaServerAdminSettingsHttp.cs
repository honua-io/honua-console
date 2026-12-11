using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Honua.Console.Shell.Services;

internal sealed record AdminSettingsEndpoint(HttpClient Http, string? AdminApiKey)
{
    private const string ApiKeyHeader = "X-API-Key";

    public static AdminSettingsEndpoint For(HttpClient http, string? adminApiKey) =>
        new(http ?? throw new ArgumentNullException(nameof(http)),
            string.IsNullOrWhiteSpace(adminApiKey) ? null : adminApiKey.Trim());

    public HttpRequestMessage CreateRequest(HttpMethod method, string relativePath)
    {
        var request = new HttpRequestMessage(method, ResolveUri(relativePath));
        if (AdminApiKey is not null)
        {
            request.Headers.TryAddWithoutValidation(ApiKeyHeader, AdminApiKey);
        }

        return request;
    }

    public Uri ResolveUri(string relativePath) => HttpAdminAccessClient.ResolveEndpointUri(Http.BaseAddress, relativePath);
}

internal static class HonuaServerAdminSettingsHttp
{
    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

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
        var fallback = $"Request failed with HTTP {(int)response.StatusCode}.";
        try
        {
            var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(text))
            {
                return fallback;
            }

            using var doc = JsonDocument.Parse(text);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return fallback;
            }

            var summary = FirstString(doc.RootElement, "detail", "message", "title") ?? fallback;
            var fieldErrors = ValidationErrors(doc.RootElement);
            return fieldErrors.Length == 0 ? summary : $"{summary} {string.Join(" ", fieldErrors)}";
        }
        catch (JsonException)
        {
            return fallback;
        }
    }

    private static string? FirstString(JsonElement root, params string[] names) =>
        names
            .Select(name => root.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String
                ? property.GetString()
                : null)
            .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));

    private static string[] ValidationErrors(JsonElement root)
    {
        if (!root.TryGetProperty("errors", out var errors) || errors.ValueKind != JsonValueKind.Object)
        {
            return [];
        }

        return errors.EnumerateObject()
            .SelectMany(field => field.Value.ValueKind == JsonValueKind.Array
                ? field.Value.EnumerateArray()
                    .Where(message => message.ValueKind == JsonValueKind.String)
                    .Select(message => $"{field.Name}: {message.GetString()}")
                : [])
            .ToArray();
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
