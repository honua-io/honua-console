namespace Honua.Console.Contracts;

// A null member leaves the stored policy unchanged.
public sealed record HonuaAdminUpdateAccessPolicyRequest
{
    // The server answers 409 when its metadata has another tag.
    public string? ExpectedMetadataEtag { get; init; }

    public bool? AllowAnonymous { get; init; }

    public bool? AllowAnonymousWrite { get; init; }

    public IReadOnlyList<string>? AllowedRoles { get; init; }

    public IReadOnlyList<string>? AllowedWriteRoles { get; init; }
}
