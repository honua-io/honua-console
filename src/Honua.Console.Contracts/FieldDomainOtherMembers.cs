using System.Text.Json;
using System.Text.Json.Serialization;

namespace Honua.Console.Contracts;

// Members the Console does not know are kept from the read and sent back on the save.
public sealed partial record HonuaAdminFieldDomain
{
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? OtherMembers { get; init; }
}

public sealed partial record HonuaAdminCodedValue
{
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? OtherMembers { get; init; }
}
