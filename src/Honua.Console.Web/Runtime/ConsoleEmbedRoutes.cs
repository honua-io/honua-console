using Microsoft.AspNetCore.Components;

namespace Honua.Console.Web.Runtime;

internal static class ConsoleEmbedRoutes
{
    // EmbedLayout audience routes: no Conversation drawer and no operator theme controls.
    private static readonly string[] AudiencePrefixes = ["/console/embed/", "/console/maps/published/"];

    internal static bool IsEmbed(NavigationManager navigation) => IsEmbed(navigation.Uri);

    internal static bool IsEmbed(string uri)
    {
        if (!Uri.TryCreate(uri, UriKind.Absolute, out var parsed)
            || (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps))
        {
            return false;
        }

        var path = parsed.AbsolutePath;
        return AudiencePrefixes.Any(prefix => path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
    }
}
