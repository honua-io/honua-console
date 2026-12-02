using System.Net;
using System.Net.Http.Headers;

namespace Honua.Console.Web;

internal sealed record SupportPortalForwardRequest
{
    public required SupportPortalBinding Binding { get; init; }

    public required HttpMethod Method { get; init; }

    public required string UpstreamPath { get; init; }

    public byte[]? Body { get; init; }
}

internal sealed record SupportPortalUpstreamReply(
    HttpStatusCode StatusCode,
    string MediaType,
    string? Body);

internal static class SupportPortalUpstreamProxy
{
    internal static async Task<SupportPortalUpstreamReply> SendAsync(
        IHttpClientFactory httpClients,
        SupportPortalForwardRequest forward,
        CancellationToken token)
    {
        var client = httpClients.CreateClient(SupportPortalBff.HttpClientName);
        using var request = BuildUpstreamRequest(forward);
        try
        {
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
            if ((int)response.StatusCode is >= 300 and < 400)
            {
                return new SupportPortalUpstreamReply(HttpStatusCode.BadGateway, "application/json", null);
            }

            var content = await BoundedStreamReader.ReadUtf8OrNullAsync(
                response.Content,
                SupportPortalBff.MaximumResponseBytes,
                token);
            if (content is null)
            {
                return new SupportPortalUpstreamReply(HttpStatusCode.BadGateway, "application/json", null);
            }

            var safeBody = ScrubConfiguredSecret(content, forward.Binding.ApiKey);
            var mediaType = ResolveJsonMediaType(response.Content.Headers.ContentType?.MediaType);
            return new SupportPortalUpstreamReply(response.StatusCode, mediaType, safeBody);
        }
        catch (HttpRequestException)
        {
            return new SupportPortalUpstreamReply(HttpStatusCode.BadGateway, "application/json", null);
        }
        catch (TaskCanceledException) when (!token.IsCancellationRequested)
        {
            return new SupportPortalUpstreamReply(HttpStatusCode.GatewayTimeout, "application/json", null);
        }
    }

    private static HttpRequestMessage BuildUpstreamRequest(SupportPortalForwardRequest forward)
    {
        var uri = new Uri(forward.Binding.BaseUri, forward.UpstreamPath);
        var request = new HttpRequestMessage(forward.Method, uri);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", forward.Binding.ApiKey);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (forward.Body is not null)
        {
            var payload = forward.Body.Length == 0 ? "{}"u8.ToArray() : forward.Body;
            request.Content = new ByteArrayContent(payload);
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        }

        return request;
    }

    private static string ScrubConfiguredSecret(string body, string apiKey) =>
        string.IsNullOrEmpty(apiKey) || !body.Contains(apiKey, StringComparison.Ordinal)
            ? body
            : body.Replace(apiKey, "[redacted]", StringComparison.Ordinal);

    private static string ResolveJsonMediaType(string? mediaType) =>
        string.Equals(mediaType, "application/problem+json", StringComparison.OrdinalIgnoreCase)
            ? "application/problem+json"
            : "application/json";
}
