using Honua.Console.Contracts;

namespace Honua.Console.IntegrationTests;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class StudioReportPublicationIntegrationCollection : ICollectionFixture<StudioReportPublicationFixture>
{
    public const string Name = "StudioReportPublicationIntegration";
}

public sealed class StudioReportPublicationFixture : HonuaServerFixtureBase
{
    public IHonuaContentPublicationClient CreatePublicationClient() =>
        new HonuaContentPublicationHttpClient(
            CreateLoopbackClient(),
            new HonuaContentPublicationClientOptions(BaseAddress, Options.StudioAdminApiKey));

    public ServerStateVerifier CreateVerifier() =>
        new(BaseAddress, Options.StudioAdminApiKey);
}
