using Honua.Console.Contracts;

namespace Honua.Console.IntegrationTests;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class PublishingWorkspaceIntegrationCollection : ICollectionFixture<PublishingWorkspaceFixture>
{
    public const string Name = "PublishingWorkspaceIntegration";
}

public sealed class PublishingWorkspaceFixture : HonuaServerFixtureBase
{
    public IHonuaContentPublicationClient CreatePublicationClient() =>
        new HonuaContentPublicationHttpClient(
            CreateHttpClient(),
            new HonuaContentPublicationClientOptions(BaseAddress, Options.StudioAdminApiKey));

    public HttpClient CreateHttpClient() => CreateLoopbackClient();
}
