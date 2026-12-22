using Honua.Console.Contracts;

namespace Honua.Console.IntegrationTests;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ShareAccessIntegrationCollection : ICollectionFixture<ShareAccessFixture>
{
    public const string Name = "ShareAccessIntegration";
}

public sealed class ShareAccessFixture : HonuaServerFixtureBase
{
    public HttpClient CreateRawClient() => CreateLoopbackClient();

    public IHonuaConsoleShareClient CreateShareClient() =>
        new HonuaConsoleShareHttpClient(
            CreateRawClient(),
            new HonuaConsoleShareClientOptions(BaseAddress, Options.StudioAdminApiKey));

    public ServerStateVerifier CreateVerifier() =>
        new(BaseAddress, Options.StudioAdminApiKey);

    public string? AdminApiKey => Options.StudioAdminApiKey;
}
