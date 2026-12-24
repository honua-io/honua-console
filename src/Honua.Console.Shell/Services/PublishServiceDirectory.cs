using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

// The services a publish can join. The server adds a layer to a service whose name matches in any letter case,
// so a new service needs a name that a completed read shows to be free.
public sealed class PublishServiceDirectory
{
    public const string Unread =
        "The list of services could not be read, so the Console cannot tell whether this name is in use. Nothing was published. Try again.";

    public const string NameTaken =
        "A service with this name exists. Choose it from the list to add a layer to it, or pick another name.";

    public IReadOnlyList<OperateServiceDetail> Services { get; private set; } = [];

    public bool IsRead { get; private set; }

    public string? Failure { get; private set; }

    public IReadOnlyList<OperateCapabilityState> States { get; private set; } = [];

    public async Task ReadAsync(IOperateTransitionDataSource source, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        try
        {
            var view = await source.GetServiceDirectoryViewAsync(cancellationToken);
            Failure = null;
            // An empty service list is complete by itself; the layers read to supplement it may fail.
            States = OperateCapabilityStateFilters.ForSurface(view.CapabilityStates, "Services");
            IsRead = States.Count == 0;
            if (IsRead) Services = view.Services;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            Failure = ex.Message;
            States = [];
            IsRead = false;
        }
    }

    public OperateServiceDetail? Find(string? serviceName) =>
        Services.FirstOrDefault(service => string.Equals(service.Name, serviceName?.Trim(), StringComparison.OrdinalIgnoreCase));

    public string? NewServiceProblem(string? serviceName) =>
        !IsRead ? Unread
        : Find(serviceName) is not null ? NameTaken
        : null;
}
