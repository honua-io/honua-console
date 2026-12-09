using Honua.Console.Shell.Services;

namespace Honua.Console.IntegrationTests;

internal static class SceneTestCapabilities
{
    public static IConsoleCapabilityManifest Served() =>
        new ConsoleCapabilityManifest([ConsoleCapabilityKeys.SceneCatalog, ConsoleCapabilityKeys.ScenePointCloudIngest]);
}
