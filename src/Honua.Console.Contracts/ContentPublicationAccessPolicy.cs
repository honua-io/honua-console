using System.Text.Json.Serialization;

namespace Honua.Console.Contracts;

public sealed record HonuaContentAccessPolicy : HonuaContentPublicationContract
{
    [JsonPropertyName("allowAnonymous")]
    public bool AllowAnonymous { get; init; }
}

public sealed partial record HonuaContentPublicationPolicy
{
    [JsonPropertyName("access")]
    public HonuaContentAccessPolicy? Access { get; init; }

    // The Console names anonymous sharing when either member has it on.
    [JsonIgnore]
    public bool AllowsAnonymousRead => Share is { AllowAnonymous: true } || Access is { AllowAnonymous: true };
}
