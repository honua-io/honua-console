namespace Honua.Console.Contracts;

public sealed partial record HonuaAdminGeoservicesImportCredentials
{
    public string? TokenUrl { get; init; }

    public string? Referer { get; init; }
}
