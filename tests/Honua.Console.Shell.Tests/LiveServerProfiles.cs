using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.Shell.Tests;

internal static class LiveServerProfiles
{
    public static InMemoryConsoleEnvironmentProfileStore Create()
    {
        var profile = new ConsoleEnvironmentProfile
        {
            Id = "live",
            DisplayName = "Live Server",
            ServerBaseUri = new Uri("https://server.example"),
            UpdatedAt = DateTimeOffset.UnixEpoch,
            Account = new ConsoleAccountBinding { AuthMode = ConsoleAccountAuthMode.AccountRbac, AccountId = "operator.live" }
        };
        return new InMemoryConsoleEnvironmentProfileStore([profile], activeProfileId: profile.Id);
    }
}
