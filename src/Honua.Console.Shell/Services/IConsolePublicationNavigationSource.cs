using Honua.Console.Contracts;

namespace Honua.Console.Shell.Services;

public sealed record ConsolePublicationLayer(string ResourceId, string Name, string GeometryType)
{
    public static ConsolePublicationLayer Project(string resourceId, string name, string? geometryType) =>
        new(resourceId, name, string.IsNullOrWhiteSpace(geometryType) ? "Unknown" : geometryType);

    // The server-wide id, which /api/v1/admin/metadata/layers/{storageLayerId} takes.
    public int? StorageLayerId { get; init; }

    public ServiceLayerIndex? ServiceLayerIndex { get; init; }
}

public sealed record ConsolePublicationLayerMatch(ConsolePublicationLayer Layer, string? ServiceName);

public interface IConsolePublicationNavigationSource
{
    Task<OperateSectionResult<HonuaAdminServicePage>> ReadServicesAsync(
        HonuaAdminCatalogQuery query, CancellationToken cancellationToken);
    Task<OperateSectionResult<IReadOnlyList<string>>> ReadConnectionsAsync(CancellationToken cancellationToken);
    Task<OperateSectionResult<IReadOnlyList<ConsolePublicationLayer>>> ReadLayersAsync(
        string serviceName, IReadOnlyList<string> connectionKeys, CancellationToken cancellationToken);
    Task<OperateSectionResult<IReadOnlyList<ConsolePublicationLayerMatch>>> SearchLayersAsync(
        string nameQuery, IReadOnlyList<string> connectionKeys, CancellationToken cancellationToken) =>
        Task.FromResult(OperateSectionResult<IReadOnlyList<ConsolePublicationLayerMatch>>.Denied(
            OperateSectionStatus.Unsupported, "Layer search is not available for this environment."));
}

public sealed class UnsupportedConsolePublicationNavigationSource : IConsolePublicationNavigationSource
{
    private static Task<OperateSectionResult<T>> Missing<T>() => Task.FromResult(
        OperateSectionResult<T>.Denied(OperateSectionStatus.Missing, "Connect an environment to browse services."));

    public Task<OperateSectionResult<HonuaAdminServicePage>> ReadServicesAsync(
        HonuaAdminCatalogQuery query, CancellationToken cancellationToken) =>
        Missing<HonuaAdminServicePage>();
    public Task<OperateSectionResult<IReadOnlyList<string>>> ReadConnectionsAsync(CancellationToken cancellationToken) =>
        Missing<IReadOnlyList<string>>();
    public Task<OperateSectionResult<IReadOnlyList<ConsolePublicationLayer>>> ReadLayersAsync(
        string serviceName, IReadOnlyList<string> connectionKeys, CancellationToken cancellationToken) =>
        Missing<IReadOnlyList<ConsolePublicationLayer>>();
}
