using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Services;

public static class ConsoleStaticHost
{
    // A static Console is built for one configured Honua API and signs in through the browser,
    // so it cannot switch to or add another server.
    public static bool IsBoundToOneServer(this IServiceProvider services) =>
        services.GetService<IConsoleBrowserAuthentication>() is not null;
}
