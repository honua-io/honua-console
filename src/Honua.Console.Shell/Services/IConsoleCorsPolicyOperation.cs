using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

public interface IConsoleCorsPolicyOperation
{
    Task<ConsoleCorsPolicy> GetCorsPolicyAsync(CancellationToken cancellationToken = default);
    Task<ConsoleCorsPolicySaveResult> SaveCorsPolicyAsync(ConsoleCorsPolicyUpdate update, CancellationToken cancellationToken = default);
}
