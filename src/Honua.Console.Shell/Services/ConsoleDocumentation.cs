using System.Reflection;

namespace Honua.Console.Shell.Services;

public static class ConsoleDocumentation
{
    public const string Home = "https://honua.io/docs/";

    public const string UpgradeGuide =
        "https://github.com/honua-io/honua-server/blob/trunk/docs/guides/deploy/upgrade-and-rollback.md";

    public static string ConsoleVersion { get; } =
        ((Assembly.GetEntryAssembly() ?? typeof(ConsoleDocumentation).Assembly).GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown")
            .Split('+')[0];
}
