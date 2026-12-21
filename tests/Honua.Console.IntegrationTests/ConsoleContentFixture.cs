using Honua.Console.Contracts;

namespace Honua.Console.IntegrationTests;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ConsoleContentIntegrationCollection : ICollectionFixture<ConsoleContentFixture>
{
    public const string Name = "ConsoleContentIntegration";
}

public sealed class ConsoleContentFixture : HonuaServerFixtureBase
{
    public IHonuaConsoleContentClient CreateContentClient() =>
        new HonuaConsoleContentHttpClient(
            CreateLoopbackClient(),
            new HonuaConsoleContentClientOptions(BaseAddress, Options.StudioAdminApiKey));
}
