using System.Net;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.Shell.Tests;

public sealed class LayerPublishServerErrorTests
{
    [Theory]
    [InlineData(HttpStatusCode.RequestTimeout)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.GatewayTimeout)]
    public async Task AnAnswerThatLeavesItOpenDoesNotSayThatTheLayerWasNotPublished(HttpStatusCode status) =>
        Assert.Equal(ConsoleWriteOutcome.UnverifiedState, (await PublishAsync(status)).State);

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Conflict)]
    [InlineData(HttpStatusCode.NotImplemented)]
    public async Task ARefusalSaysThatTheLayerWasNotPublished(HttpStatusCode status) =>
        Assert.NotEqual(ConsoleWriteOutcome.UnverifiedState, (await PublishAsync(status)).State);

    [Fact]
    public async Task ATableThatThisHostCannotPublishIsRefusedWithTheServersReason()
    {
        var result = await PublishAsync(
            HttpStatusCode.ServiceUnavailable,
            """{ "code": "durable-runner-required", "detail": "A publish above the row threshold is refused." }""");

        Assert.NotEqual(ConsoleWriteOutcome.UnverifiedState, result.State);
        Assert.Contains("above the row threshold is refused", result.Detail, StringComparison.Ordinal);
    }

    private static async Task<ServiceLayerPublishResult> PublishAsync(HttpStatusCode status, string body = "{}")
    {
        var address = new Uri("https://honua.example/");
        var client = new HttpClient(ScriptedHttpHandler.Returning(status, body)) { BaseAddress = address };
        var operation = new HonuaServerServiceLayerPublishOperation(new HonuaAdminOperateHttpClient(client, new HonuaAdminOperateClientOptions(address)));
        return await operation.PublishAsync(
            new() { ConnectionId = "main", Schema = "public", Table = "parcels", LayerName = "Parcels", ServiceName = "city" });
    }
}
