namespace Honua.Console.Contracts;

public sealed record HonuaAdminLayerFilter
{
    public int LayerId { get; init; }

    public HonuaAdminPermanentFilter? PermanentFilter { get; init; }
}

// Language is arcgis-sql, cql2-text, or cql2-json, and the expression is capped at 4096 characters.
public sealed record HonuaAdminPermanentFilter
{
    public string Expression { get; init; } = string.Empty;

    public string? Language { get; init; }
}

// Null is serialized on purpose so the server clears the saved filter.
public sealed record HonuaAdminLayerFilterUpdate
{
    public HonuaAdminPermanentFilter? PermanentFilter { get; init; }
}
