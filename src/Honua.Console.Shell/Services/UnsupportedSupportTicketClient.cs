using Honua.Console.Contracts;

namespace Honua.Console.Shell.Services;

public sealed class UnsupportedSupportTicketClient : IConsoleSupportTicketClient
{
    private const string Message =
        "This Console has no channel for sending a support ticket or opening one.";

    public bool IsConfigured => false;

    public Task<SupportTicketResult> CreateTicketAsync(
        CreateSupportTicketRequest request,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(SupportTicketResult.Denied(OperateSectionStatus.Unsupported, Message));

    public Task<SupportTicketResult> GetTicketAsync(
        string ticketId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(SupportTicketResult.Denied(OperateSectionStatus.Unsupported, Message));

    public Task<SupportTicketResult> RevokeSessionAsync(
        string ticketId,
        string? reason = null,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(SupportTicketResult.Denied(OperateSectionStatus.Unsupported, Message));
}
