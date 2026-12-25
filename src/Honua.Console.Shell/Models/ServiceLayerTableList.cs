namespace Honua.Console.Shell.Models;

public sealed record ServiceLayerTableList(IReadOnlyList<ServiceLayerPublishTable> Tables)
{
    public static ServiceLayerTableList Empty { get; } = new([]);

    public IReadOnlyList<string> UnlistedSchemas { get; init; } = [];

    public string? UnlistedSchemasReason { get; init; }
}
