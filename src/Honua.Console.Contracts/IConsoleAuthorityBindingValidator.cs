namespace Honua.Console.Contracts;

// Host-only request metadata. Never serialized and never taken from browser headers.
public interface IConsoleAuthorityBindingValidator
{
    Task<bool> IsCurrentAsync(string binding, CancellationToken cancellationToken = default);
    async Task<ConsoleAuthorityCheck> CheckWithServerAsync(string binding, CancellationToken cancellationToken = default) =>
        await IsCurrentAsync(binding, cancellationToken) ? ConsoleAuthorityCheck.Current : ConsoleAuthorityCheck.Changed;
    Task<string?> CaptureAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
}
