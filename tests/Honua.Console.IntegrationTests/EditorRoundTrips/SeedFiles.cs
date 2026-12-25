namespace Honua.Console.IntegrationTests.EditorRoundTrips;

internal static class SeedFiles
{
    public static string Read(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "EditorRoundTrips", name));
}
