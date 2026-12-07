using Honua.Console.Shell.Models;

namespace Honua.Console.Shell.Pages;

public partial class OperateImportServicePage
{
    private string AuthCredentialNote => _authMode == "oauth"
        ? "OAuth client credentials are sent for discovery only and are not stored. Use Token / API key, HTTP Basic, or GeoServices token to queue GeoServices imports."
        : "Credentials are sent for discovery and, when you queue an import, held encrypted by the server for the job only. Console does not store them.";

    private (ConsoleServiceImportAuth? Auth, string? Error) ResolveImportAuth()
    {
        if (!TryBuildAuth(out var auth, out var error))
        {
            return (null, error);
        }

        if (string.Equals(auth?.Mode, "oauth", StringComparison.OrdinalIgnoreCase))
        {
            return (null, "OAuth client credentials work for discovery only. Switch to Token / API key, HTTP Basic, or GeoServices token to queue GeoServices imports.");
        }

        return (auth, null);
    }
}
