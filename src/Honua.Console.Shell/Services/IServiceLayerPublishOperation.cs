using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Services;

public interface IServiceLayerPublishOperation
{
    Task<ServiceLayerPublishResult> PublishAsync(
        ServiceLayerPublishCommand command,
        CancellationToken cancellationToken = default);

    Task<ServiceLayerPublishResult> ReadPublishJobAsync(
        ServiceLayerPublishJob job,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new ServiceLayerPublishResult { State = "Unavailable", Detail = "This Console cannot read publish jobs." });

    Task<IReadOnlyList<ServiceLayerPublishTable>> ListTablesAsync(
        string connectionId,
        CancellationToken cancellationToken = default);
}
