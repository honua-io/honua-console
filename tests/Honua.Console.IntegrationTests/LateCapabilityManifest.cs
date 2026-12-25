using Honua.Console.Shell.Services;

namespace Honua.Console.IntegrationTests;

// Advertises nothing until it is told to, as when a second refresh replaces the one that a page waited for.
internal sealed class LateCapabilityManifest : IConsoleCapabilityManifest
{
    private bool _isRead;

    public event Action? Changed;

    public TaskCompletionSource? FirstRefresh { get; init; }

    public Task RefreshAsync(CancellationToken cancellationToken = default) => FirstRefresh?.Task ?? Task.CompletedTask;

    public bool IsAdvertised(string capabilityKey) => _isRead;

    public void Complete()
    {
        _isRead = true;
        Changed?.Invoke();
    }
}
