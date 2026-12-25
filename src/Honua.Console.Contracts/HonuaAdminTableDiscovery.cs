namespace Honua.Console.Contracts;

public sealed record HonuaAdminTableDiscovery
{
    public IReadOnlyList<HonuaAdminTableInfo>? Tables { get; init; }

    // Schemas that hold spatial tables the server leaves out of Tables.
    public IReadOnlyList<string>? HiddenSchemas { get; init; }

    public string? HiddenSchemasReason { get; init; }
}
