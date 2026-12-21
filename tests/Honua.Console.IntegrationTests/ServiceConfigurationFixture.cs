using Honua.Console.Contracts;

namespace Honua.Console.IntegrationTests;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ServiceConfigurationIntegrationCollection : ICollectionFixture<ServiceConfigurationFixture>
{
    public const string Name = "ServiceConfigurationIntegration";
}

public sealed class ServiceConfigurationFixture : HonuaServerFixtureBase
{
    protected override string? ExternalBaseUriSkipReason =>
        "The service-configuration round-trips seed a PostGIS table directly and require the "
        + "Testcontainers PostGIS; set HONUA_CONSOLE_SERVER_IMAGE instead of HONUA_CONSOLE_EXTERNAL_BASE_URL.";

    public IHonuaAdminOperateClient CreateOperateClient() =>
        new HonuaAdminOperateHttpClient(
            CreateHttpClient(),
            new HonuaAdminOperateClientOptions(BaseAddress, Options.StudioAdminApiKey));

    public ServerStateVerifier CreateVerifier() =>
        new(BaseAddress, Options.StudioAdminApiKey);

    public HttpClient CreateHttpClient() => CreateLoopbackClient();
}
