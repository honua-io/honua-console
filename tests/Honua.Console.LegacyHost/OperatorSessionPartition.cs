using System.Security.Cryptography;
using System.Text;

namespace Honua.Console.Web;

internal static class OperatorSessionPartition
{
    internal static string For(string operatorKey, string profileId, Uri? serverBase = null) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(operatorKey.Length + ":" + operatorKey + profileId.Length + ":" + profileId + ":" + (serverBase?.GetComponents(UriComponents.SchemeAndServer | UriComponents.Path, UriFormat.UriEscaped).TrimEnd('/') ?? ""))));

    internal static bool Matches(Microsoft.Extensions.Primitives.StringValues partition, string expected) =>
        partition.Count == 1 && string.Equals(partition[0], expected, StringComparison.Ordinal);

    internal static bool MatchesBrowserPartition(HttpContext context, Honua.Console.Shell.Models.ConsoleEnvironmentProfile profile)
    {
        var operators = context.RequestServices.GetRequiredService<Honua.Console.Web.Auth.IConsoleOperatorContext>();
        return operators.HasOperator && Matches(context.Request.Headers["X-Honua-Session-Partition"],
            For(operators.RequireOperatorKey(), profile.Id, profile.ServerBaseUri));
    }
}
