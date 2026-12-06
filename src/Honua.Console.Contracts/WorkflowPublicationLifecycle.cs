using System.Text.Json.Serialization;

namespace Honua.Console.Contracts;

public partial interface IWorkflowPackageApiClient
{
    Task<WorkflowEndpointResult<WorkflowPublication>> SetPublicationStatusAsync(
        string publicationId,
        WorkflowPublicationStatus status,
        CancellationToken cancellationToken = default);

    Task<WorkflowEndpointResult<WorkflowPublication>> DeletePublicationAsync(
        string publicationId,
        CancellationToken cancellationToken = default);
}

public sealed partial class HttpWorkflowPackageApiClient
{
    public Task<WorkflowEndpointResult<WorkflowPublication>> SetPublicationStatusAsync(
        string publicationId,
        WorkflowPublicationStatus status,
        CancellationToken cancellationToken = default) =>
        SendAsync<SetWorkflowPublicationStatusRequest, WorkflowPublication>(
            HttpMethod.Post,
            $"{ConsoleRoot}/workflow-publications/{Uri.EscapeDataString(publicationId)}/status",
            new SetWorkflowPublicationStatusRequest { Status = status },
            "POST /api/v1/console/workflow-publications/{publicationId}/status",
            cancellationToken);

    public Task<WorkflowEndpointResult<WorkflowPublication>> DeletePublicationAsync(
        string publicationId,
        CancellationToken cancellationToken = default) =>
        SendAsync<object, WorkflowPublication>(
            HttpMethod.Delete,
            $"{ConsoleRoot}/workflow-publications/{Uri.EscapeDataString(publicationId)}",
            null,
            "DELETE /api/v1/console/workflow-publications/{publicationId}",
            cancellationToken);
}

public sealed record SetWorkflowPublicationStatusRequest
{
    [JsonPropertyName("status")] public WorkflowPublicationStatus Status { get; init; }
}
