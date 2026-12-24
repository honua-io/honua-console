using Honua.Console.Contracts;

namespace Honua.Console.Shell.Services;

public interface IConsoleSupportTicketClient
{
    // False when no support channel is connected, so that no page offers a ticket that cannot be sent.
    bool IsConfigured => true;

    Task<SupportTicketResult> CreateTicketAsync(
        CreateSupportTicketRequest request,
        CancellationToken cancellationToken = default);

    Task<SupportTicketResult> GetTicketAsync(
        string ticketId,
        CancellationToken cancellationToken = default);

    Task<SupportTicketResult> RevokeSessionAsync(
        string ticketId,
        string? reason = null,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(SupportTicketResult.Denied(
            OperateSectionStatus.Unsupported,
            "Support session revocation is not supported by this client."));
}

public sealed record SupportTicketResult
{
    public OperateSectionStatus Status { get; init; }

    public SupportTicketResponse? Value { get; init; }

    public string Message { get; init; } = string.Empty;

    public TerminalFailureReceipt? Receipt { get; init; }

    public bool IsAllowed => Status == OperateSectionStatus.Allowed && Value is not null;

    public static SupportTicketResult Allowed(SupportTicketResponse value) =>
        new() { Status = OperateSectionStatus.Allowed, Value = value };

    public static SupportTicketResult Denied(
        OperateSectionStatus status,
        string message,
        TerminalFailureReceipt? receipt = null) =>
        new() { Status = status, Message = message, Receipt = receipt };
}
