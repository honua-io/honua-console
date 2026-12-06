using System.Reflection;

namespace Honua.Console.Shell.Services;

public static class ConsoleDocumentation
{
    public const string Home = "https://honua.io/docs/";

    public static string ConsoleVersion { get; } =
        ((Assembly.GetEntryAssembly() ?? typeof(ConsoleDocumentation).Assembly).GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown")
            .Split('+')[0];
}
