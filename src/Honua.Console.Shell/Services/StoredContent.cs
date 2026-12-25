using System.Text.Json;
using System.Text.Json.Nodes;

namespace Honua.Console.Shell.Services;

internal static class StoredContent
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    // The server's store may return the members of an object in another order.
    public static bool Matches<T>(T stored, T sent) =>
        JsonNode.DeepEquals(JsonSerializer.SerializeToNode(stored, Options), JsonSerializer.SerializeToNode(sent, Options));
}
