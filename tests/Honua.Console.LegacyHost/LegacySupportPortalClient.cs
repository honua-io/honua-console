using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Honua.Console.Contracts;
using Honua.Console.Shell.Services;
using Honua.Console.Web.Auth;

namespace Honua.Console.Web;

// Operator-aware server-side client for interactive circuits so reads and mutations enforce operator identity without loopback cookie round-trips.
internal sealed class LegacySupportPortalClient(
    IConsoleOperatorContext operatorContext,
    IConfiguration configuration,
    IServiceProvider services) : IConsoleSupportPortalClient
{
    private const string SignInRequiredMessage = "Sign in to Honua before accessing Support & Advisories.";

    public async Task<SupportPortalResult<SupportPreflightResponse>> RunPreflightAsync(
        SupportPreflightRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var raw = JsonSerializer.SerializeToUtf8Bytes(request, SupportPortalJsonContext.Default.SupportPreflightRequest);
        var (enriched, error) = await SupportPortalPreflightEnricher.AttachContextAsync(services, raw, cancellationToken);
        if (error is not null || enriched is null)
        {
            return SupportPortalResult<SupportPreflightResponse>.Denied(
                OperateSectionStatus.Rejected,
                "Support preflight payload is invalid.");
        }

        return await SendAsync(
            new PortalCall(HttpMethod.Post, SupportPortalRoutes.UpstreamPreflight, enriched),
            SupportPortalJsonContext.Default.SupportPreflightResponse,
            cancellationToken);
    }

    public Task<SupportPortalResult<IReadOnlyList<SupportTicketResponse>>> ListTicketsAsync(
        CancellationToken cancellationToken = default) =>
        SendAsync(
            new PortalCall(HttpMethod.Get, SupportPortalRoutes.UpstreamTickets),
            SupportPortalJsonContext.Default.IReadOnlyListSupportTicketResponse,
            cancellationToken);

    public Task<SupportPortalResult<SupportTicketResponse>> CreateTicketAsync(
        CreateSupportTicketRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var payload = JsonSerializer.SerializeToUtf8Bytes(request, SupportPortalJsonContext.Default.CreateSupportTicketRequest);
        return SendAsync(
            new PortalCall(HttpMethod.Post, SupportPortalRoutes.UpstreamTickets, payload),
            SupportPortalJsonContext.Default.SupportTicketResponse,
            cancellationToken);
    }

    public Task<SupportPortalResult<SupportTicketResponse>> ApproveTicketAsync(
        string ticketId,
        SupportApproveTicketRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var normalizedId = ticketId?.Trim();
        if (!SupportPortalBindingResolver.IsSafeTicketId(normalizedId))
        {
            return Task.FromResult(SupportPortalResult<SupportTicketResponse>.Denied(
                OperateSectionStatus.Rejected,
                "The ticket identifier is invalid."));
        }

        var payload = JsonSerializer.SerializeToUtf8Bytes(request, SupportPortalJsonContext.Default.SupportApproveTicketRequest);
        return SendAsync(
            new PortalCall(HttpMethod.Post, SupportPortalRoutes.UpstreamApproveTicket(normalizedId!), payload),
            SupportPortalJsonContext.Default.SupportTicketResponse,
            cancellationToken);
    }

    public Task<SupportPortalResult<SupportRevokeAccessResponse>> RevokeAccessAsync(
        string ticketId,
        string? reason = null,
        CancellationToken cancellationToken = default)
    {
        var normalizedId = ticketId?.Trim();
        if (!SupportPortalBindingResolver.IsSafeTicketId(normalizedId))
        {
            return Task.FromResult(SupportPortalResult<SupportRevokeAccessResponse>.Denied(
                OperateSectionStatus.Rejected,
                "The ticket identifier is invalid."));
        }

        var payload = JsonSerializer.SerializeToUtf8Bytes(
            new SupportRevokeAccessRequest { Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim() },
            SupportPortalJsonContext.Default.SupportRevokeAccessRequest);
        return SendAsync(
            new PortalCall(HttpMethod.Post, SupportPortalRoutes.UpstreamRevokeAccess(normalizedId!), payload),
            SupportPortalJsonContext.Default.SupportRevokeAccessResponse,
            cancellationToken);
    }

    public Task<SupportPortalResult<SupportSecurityAdvisoriesResponse>> ListAdvisoriesAsync(
        CancellationToken cancellationToken = default) =>
        SendAsync(
            new PortalCall(HttpMethod.Get, SupportPortalRoutes.UpstreamSecurityAdvisories),
            SupportPortalJsonContext.Default.SupportSecurityAdvisoriesResponse,
            cancellationToken);

    public Task<SupportPortalResult<SupportFleetInstancesResponse>> ListFleetInstancesAsync(
        CancellationToken cancellationToken = default) =>
        SendAsync(
            new PortalCall(HttpMethod.Get, SupportPortalRoutes.UpstreamFleetInstances),
            SupportPortalJsonContext.Default.SupportFleetInstancesResponse,
            cancellationToken);

    private async Task<SupportPortalResult<T>> SendAsync<T>(
        PortalCall call,
        JsonTypeInfo<T> responseType,
        CancellationToken cancellationToken)
    {
        if (!operatorContext.HasOperator)
        {
            return SupportPortalResult<T>.Denied(OperateSectionStatus.Forbidden, SignInRequiredMessage);
        }

        var binding = SupportPortalBindingResolver.TryResolve(configuration);
        if (binding is null)
        {
            return SupportPortalResult<T>.Denied(OperateSectionStatus.Unsupported, SupportPortalBff.UnconfiguredMessage);
        }

        var httpClients = services.GetRequiredService<IHttpClientFactory>();
        var forward = new SupportPortalForwardRequest
        {
            Binding = binding,
            Method = call.Method,
            UpstreamPath = call.UpstreamPath,
            Body = call.Body
        };
        var reply = await SupportPortalUpstreamProxy.SendAsync(httpClients, forward, cancellationToken);
        return DecodeReply(reply, responseType);
    }

    private static SupportPortalResult<T> DecodeReply<T>(
        SupportPortalUpstreamReply reply,
        JsonTypeInfo<T> responseType)
    {
        if ((int)reply.StatusCode is < 200 or >= 300)
        {
            return HttpConsoleSupportPortalClient.ParseErrorResult<T>(reply.StatusCode, reply.Body);
        }

        if (string.IsNullOrWhiteSpace(reply.Body))
        {
            return SupportPortalResult<T>.Denied(
                OperateSectionStatus.Unavailable,
                "The Support Portal proxy returned an empty response.");
        }

        try
        {
            var value = JsonSerializer.Deserialize(reply.Body, responseType);
            return value is null
                ? SupportPortalResult<T>.Denied(OperateSectionStatus.Unavailable, "The Support Portal proxy returned an empty response.")
                : SupportPortalResult<T>.Allowed(value);
        }
        catch (JsonException)
        {
            return SupportPortalResult<T>.Denied(
                OperateSectionStatus.Unavailable,
                "The Support Portal proxy returned an unreadable response.");
        }
    }

    private sealed record PortalCall(HttpMethod Method, string UpstreamPath, byte[]? Body = null);
}
