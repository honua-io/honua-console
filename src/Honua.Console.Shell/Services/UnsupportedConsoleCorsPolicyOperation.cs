using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

public sealed class UnsupportedConsoleCorsPolicyOperation : IConsoleCorsPolicyOperation
{
    public Task<ConsoleCorsPolicy> GetCorsPolicyAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(ConsoleCorsPolicy.Unbound(
            "Connect to a live Honua server to manage CORS allowed origins."));

    public Task<ConsoleCorsPolicySaveResult> SaveCorsPolicyAsync(
        ConsoleCorsPolicyUpdate update,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new ConsoleCorsPolicySaveResult
        {
            Succeeded = false,
            Unsupported = true,
            State = "Unsupported",
            Detail = "CORS allowed origins cannot be edited in offline mode."
        });
}
