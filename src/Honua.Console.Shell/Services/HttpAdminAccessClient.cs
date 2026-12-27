using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Services;

public sealed partial class HttpAdminAccessClient : IAdminAccessClient, IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly HttpClient? _httpClient;
    private readonly bool _ownsHttpClient;

    public HttpAdminAccessClient(HttpClient httpClient)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
    }

    [ActivatorUtilitiesConstructor]
    public HttpAdminAccessClient(IHonuaAdminOperateClient client, IServiceProvider serviceProvider)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(serviceProvider);

        if (serviceProvider.GetService<IHonuaServerBoundClientFactory>() is not null
            || (serviceProvider.GetService<IConsoleEnvironmentProfileStore>() is not null
                && serviceProvider.GetService<IConsoleAccountSessionStore>() is not null))
        {
            _httpClient = HonuaServerClientFactory.Create(serviceProvider, client.BaseUri);
            _ownsHttpClient = true;
        }
    }

    public void Dispose()
    {
        if (_ownsHttpClient)
        {
            _httpClient?.Dispose();
        }
    }

    internal static Uri ResolveEndpointUri(Uri? baseAddress, string relativePath)
    {
        var relative = relativePath.StartsWith('/') ? relativePath[1..] : relativePath;
        if (baseAddress is null)
        {
            return new Uri(relative, UriKind.Relative);
        }

        var normalizedBase = baseAddress.AbsoluteUri.EndsWith('/')
            ? baseAddress
            : new Uri(baseAddress.AbsoluteUri + "/", UriKind.Absolute);
        return new Uri(normalizedBase, relative);
    }

    private Uri ResolveUri(string relativePath) => ResolveEndpointUri(_httpClient?.BaseAddress, relativePath);

    private async Task<AdminAccessOperationResult<T>> SendMutationAsync<T>(
        AdminMutationSpec<T> spec,
        CancellationToken cancellationToken)
    {
        if (_httpClient is null)
        {
            return AdminAccessOperationResult<T>.Fail("Missing binding", spec.UnboundMessage);
        }

        try
        {
            using var request = BuildMutationRequest(spec);
            using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (ConsoleWriteOutcome.IsUnverified(request))
            {
                return AdminAccessOperationResult<T>.Fail(
                    ConsoleWriteOutcome.UnverifiedState,
                    ConsoleWriteOutcome.UnverifiedDetail);
            }

            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return MapMutationResponse(spec, response.StatusCode, body);
        }
        catch (Exception ex) when (IsTransient(ex, cancellationToken))
        {
            return AdminAccessOperationResult<T>.Fail("Unavailable", spec.TransientFailureMessage);
        }
    }

    private HttpRequestMessage BuildMutationRequest<T>(AdminMutationSpec<T> spec)
    {
        var request = new HttpRequestMessage(spec.Method, ResolveUri(spec.Path));
        if (spec.Payload is not null)
        {
            request.Content = JsonContent.Create(spec.Payload, options: JsonOptions);
        }

        return request;
    }

    private static AdminAccessOperationResult<T> MapMutationResponse<T>(
        AdminMutationSpec<T> spec,
        HttpStatusCode statusCode,
        string body)
    {
        if (spec.UnsupportedMessage is not null && IsUnsupportedStatus(spec, statusCode))
        {
            return AdminAccessOperationResult<T>.NotSupported(spec.UnsupportedMessage);
        }

        if ((int)statusCode is < 200 or >= 300)
        {
            return AdminAccessOperationResult<T>.Fail(
                MapStatusState(statusCode),
                ExtractErrorMessage(body) ?? $"{spec.ErrorPrefix} (HTTP {(int)statusCode}).");
        }

        T? parsed;
        try
        {
            parsed = spec.ParseSuccess(body);
        }
        catch (JsonException)
        {
            return AdminAccessOperationResult<T>.Fail(
                "Unreadable response",
                "The Honua server returned an unreadable response. Refresh to verify the change before trying again.");
        }

        return new AdminAccessOperationResult<T>
        {
            Succeeded = true,
            State = "Updated",
            Detail = spec.SuccessDetail,
            Data = parsed,
        };
    }

    private static bool IsUnsupportedStatus<T>(AdminMutationSpec<T> spec, HttpStatusCode statusCode) =>
        statusCode is HttpStatusCode.MethodNotAllowed or HttpStatusCode.NotImplemented
        || (spec.TreatNotFoundAsUnsupported && statusCode == HttpStatusCode.NotFound);

    private static string MapStatusState(HttpStatusCode status) => status switch
    {
        HttpStatusCode.Unauthorized => "Unauthorized",
        HttpStatusCode.Forbidden => "Forbidden",
        HttpStatusCode.Conflict => "Conflict",
        HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity => "Rejected",
        HttpStatusCode.NotFound => "Not found",
        HttpStatusCode.MethodNotAllowed or HttpStatusCode.NotImplemented => "Unsupported",
        _ => "Unavailable",
    };

    private static string? ExtractErrorMessage(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return null;
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
            foreach (var key in new[] { "detail", "message", "title" })
            {
                if (ReadString(doc.RootElement, key) is { } message && !string.IsNullOrWhiteSpace(message))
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

    private static bool IsTransient(Exception ex, CancellationToken cancellationToken) =>
        ex is HttpRequestException or JsonException or IOException
        || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested);

    private sealed record AdminMutationSpec<T>
    {
        public required HttpMethod Method { get; init; }

        public required string Path { get; init; }

        public object? Payload { get; init; }

        public required string SuccessDetail { get; init; }

        public required Func<string, T?> ParseSuccess { get; init; }

        public string UnboundMessage { get; init; } = "Connect to a Honua server to perform this action.";

        public string? UnsupportedMessage { get; init; }

        public bool TreatNotFoundAsUnsupported { get; init; }

        public string ErrorPrefix { get; init; } = "Server rejected the request";

        public string TransientFailureMessage { get; init; } =
            "Could not reach the Honua server. Check the connection and try again.";
    }
}
