namespace Honua.Console.Contracts;

public sealed partial record HonuaAdminExternalServiceDiscovery
{
    // Folders, services and layers of the source that the server left out, and why.
    public IReadOnlyList<string>? Warnings { get; init; }
}
