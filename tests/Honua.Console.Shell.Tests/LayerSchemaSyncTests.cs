using System.Net;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.Shell.Tests;

public sealed class LayerSchemaSyncTests
{
    [Theory]
    [InlineData(null, "The sync changed no published field (1 field(s)).")]
    [InlineData("\"unpublishedSourceColumns\": [],", "Schema is already up to date (1 field(s)).")]
    public async Task ASchemaIsOnlyCalledUpToDateWhenEveryColumnWasCompared(string? comparison, string detail)
    {
        var answer = $$"""{ "success": true, "data": { "addedFields": [], {{comparison}} "fields": [ { "name": "status" } ] } }""";

        var result = await SyncAsync(ScriptedHttpHandler.Returning(HttpStatusCode.OK, answer));

        Assert.Equal(detail, result.Detail);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadGateway, "")]
    [InlineData(HttpStatusCode.GatewayTimeout, "<html>")]
    public async Task AGatewayErrorDoesNotSayThatTheSyncFailed(HttpStatusCode status, string body)
    {
        var result = await SyncAsync(ScriptedHttpHandler.Returning(status, body));

        Assert.Equal(ConsoleWriteOutcome.UnverifiedState, result.State);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadGateway, "The database refused the connection.")]
    [InlineData(HttpStatusCode.NotFound, "Layer 42 does not exist.")]
    public async Task ARefusedSyncShowsWhatTheServerSaid(HttpStatusCode status, string message)
    {
        var result = await SyncAsync(ScriptedHttpHandler.Returning(status, $$"""{ "detail": "{{message}}" }"""));

        Assert.False(result.Unsupported);
        Assert.Equal(message, result.Detail);
    }

    [Theory]
    [InlineData("", "The sync changed no published field (1 field(s)). The source table also has 2 column(s) that this layer does not publish: owner, zoning.")]
    [InlineData("\"legacy\"", "Table schema synced: 1 removed (legacy). The source table also has 2 column(s) that this layer does not publish: owner, zoning.")]
    public async Task ASyncNamesTheColumnsThatAreNotPublished(string removed, string detail)
    {
        var answer = $$"""
            { "success": true, "data": { "addedFields": [], "removedFields": [{{removed}}], "updatedFields": [],
              "unpublishedSourceColumns": ["owner", "zoning"], "fields": [ { "name": "status" } ] } }
            """;

        var result = await SyncAsync(ScriptedHttpHandler.Returning(HttpStatusCode.OK, answer));

        Assert.True(result.Succeeded);
        Assert.Equal(detail, result.Detail);
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("<html>")]
    public async Task ASyncAnswerWithoutAResultIsNotASuccess(string answer)
    {
        var result = await SyncAsync(ScriptedHttpHandler.Returning(HttpStatusCode.OK, answer));

        Assert.False(result.Succeeded);
        Assert.Equal(ConsoleWriteOutcome.UnverifiedState, result.State);
    }

    [Fact]
    public async Task ASyncWithoutAnAnswerIsNotShownAsNotSent()
    {
        var result = await SyncAsync(new DelegateHttpHandler((_, _) => throw new HttpRequestException("The connection was closed.")));

        Assert.Equal(ConsoleWriteOutcome.UnverifiedState, result.State);
    }

    private static async Task<ConsoleSyncSchemaResult> SyncAsync(HttpMessageHandler handler)
    {
        var address = new Uri("https://honua.example/");
        var client = new HttpClient(handler) { BaseAddress = address };
        using var operation = new HonuaServerConsoleLayerFieldsOperation(
            new HonuaAdminOperateHttpClient(client, new HonuaAdminOperateClientOptions(address)), client);
        return await operation.SyncSchemaAsync(42);
    }
}
