namespace Honua.Console.Shell.Models;

// The recovery requests of one page. An answer can arrive after another operation was opened, also in another panel.
public sealed class DeployRecoveryRequests
{
    private readonly Dictionary<string, DeployRecoveryRequest> _byOperation = new(StringComparer.Ordinal);

    public event Action? Changed;

    public DeployRecoveryRequest? For(string operationId) => _byOperation.GetValueOrDefault(operationId);

    public void Keep(DeployRecoveryRequest request)
    {
        _byOperation[request.OperationId] = request;
        Changed?.Invoke();
    }
}
