using System.Text.Json;
using System.Text.Json.Serialization;

namespace Honua.Console.Contracts;

// A save replaces the whole form on the server, so whatever the Console does not model has to be sent back as it came.
public abstract record HonuaFormContract
{
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? UnknownProperties { get; init; }
}
