using Honua.Console.Contracts;

namespace Honua.Console.IntegrationTests;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ContentPublicationIntegrationCollection : ICollectionFixture<ContentPublicationFixture>
{
    public const string Name = "ContentPublicationIntegration";
}

public sealed class ContentPublicationFixture : HonuaServerFixtureBase
{
    public HttpClient CreateRawClient() => CreateLoopbackClient();

    public IHonuaContentPublicationClient CreateContentPublicationClient() =>
        new HonuaContentPublicationHttpClient(
            CreateRawClient(),
            new HonuaContentPublicationClientOptions(BaseAddress, Options.StudioAdminApiKey));

    public ServerStateVerifier CreateVerifier() =>
        new(BaseAddress, Options.StudioAdminApiKey);

    public string? AdminApiKey => Options.StudioAdminApiKey;

    // Dev-auth bypass authenticates every request, including the anonymous probe, so denial assertions are skipped only for that profile.
    public bool DevAuthBypassEnabled =>
        (Options.ServerEnvironment ?? string.Empty)
            .Split([';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(entry => entry.Split('=', 2))
            .Any(parts =>
                parts.Length == 2
                && parts[0].Trim().Equals("HONUA_DEV_AUTH_ALLOW_BYPASS", StringComparison.OrdinalIgnoreCase)
                && parts[1].Trim() is var value
                && (value.Equals("true", StringComparison.OrdinalIgnoreCase)
                    || value == "1"
                    || value.Equals("yes", StringComparison.OrdinalIgnoreCase)));
}
