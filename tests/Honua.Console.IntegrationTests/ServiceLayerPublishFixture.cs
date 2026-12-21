using Honua.Console.Contracts;

namespace Honua.Console.IntegrationTests;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ServiceLayerPublishIntegrationCollection : ICollectionFixture<ServiceLayerPublishFixture>
{
    public const string Name = "ServiceLayerPublishIntegration";
}

public sealed class ServiceLayerPublishFixture : HonuaServerFixtureBase
{
    protected override string? ExternalBaseUriSkipReason =>
        "The service-layer-publish round-trip seeds a PostGIS table directly and requires the "
        + "Testcontainers PostGIS; set HONUA_CONSOLE_SERVER_IMAGE instead of HONUA_CONSOLE_EXTERNAL_BASE_URL.";

    public IHonuaAdminOperateClient CreateOperateClient() =>
        new HonuaAdminOperateHttpClient(
            CreateHttpClient(),
            new HonuaAdminOperateClientOptions(BaseAddress, Options.StudioAdminApiKey));

    public ServerStateVerifier CreateVerifier() =>
        new(BaseAddress, Options.StudioAdminApiKey);

    public HttpClient CreateHttpClient() => CreateLoopbackClient();
}
