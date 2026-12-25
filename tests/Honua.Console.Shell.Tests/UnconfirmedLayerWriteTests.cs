using System.Net;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.Shell.Tests;

public sealed class UnconfirmedLayerWriteTests
{
    private const string StoredFields = """
        { "success": true, "data": { "layerId": 5, "fields": [ { "name": "status", "type": "esriFieldTypeString", "alias": "Status", "hidden": false } ] } }
        """;

    public static TheoryData<HttpStatusCode, string> AnswersWithoutAnOutcome => new()
    {
        { HttpStatusCode.RequestTimeout, "" },
        { HttpStatusCode.OK, "<html></html>" },
    };

    [Theory]
    [MemberData(nameof(AnswersWithoutAnOutcome))]
    public async Task AFilterSaveIsNotConfirmed(HttpStatusCode status, string body)
    {
        var operation = new HonuaServerConsoleLayerFilterOperation(Client(status, body));

        var saved = await operation.SaveFilterAsync(5, new ConsoleLayerFilterDraft("status = 1", "arcgis-sql"));
        var cleared = await operation.ClearFilterAsync(5);

        Assert.Equal((ConsoleWriteOutcome.UnverifiedState, ConsoleWriteOutcome.UnverifiedDetail), (saved.State, saved.Detail));
        Assert.Equal((ConsoleWriteOutcome.UnverifiedState, ConsoleWriteOutcome.UnverifiedDetail), (cleared.State, cleared.Detail));
    }

    [Theory]
    [MemberData(nameof(AnswersWithoutAnOutcome))]
    public async Task AFieldSaveIsNotConfirmed(HttpStatusCode status, string body)
    {
        using var operation = new HonuaServerConsoleLayerFieldsOperation(Client(status, body));

        var result = await operation.SetFieldsConfigurationAsync(5, [new ConsoleFieldConfigurationChange { FieldName = "status", Alias = "State" }]);

        Assert.Equal(ConsoleWriteOutcome.UnverifiedState, result.State);
    }

    [Theory]
    [MemberData(nameof(AnswersWithoutAnOutcome))]
    public async Task AnEditingSaveIsNotConfirmed(HttpStatusCode status, string body)
    {
        using var operation = new HonuaServerConsoleLayerMetadataOperation(Client(status, body));

        var result = await operation.SetEditingAsync(new() { ServiceName = "maui", ServiceLayerIndex = new ServiceLayerIndex(5), AllowUpdate = true });

        Assert.Equal(ConsoleWriteOutcome.UnverifiedState, result.State);
    }

    private static HonuaAdminOperateHttpClient Client(HttpStatusCode writeStatus, string writeAnswer)
    {
        var address = new Uri("https://honua.test");
        var handler = new DelegateHttpHandler((request, _) => Task.FromResult(request.Method == HttpMethod.Get
            ? ScriptedHttpHandler.Response(HttpStatusCode.OK, StoredFields)
            : ScriptedHttpHandler.Response(writeStatus, writeAnswer)));
        return new(new HttpClient(handler) { BaseAddress = address }, new HonuaAdminOperateClientOptions(address));
    }
}
