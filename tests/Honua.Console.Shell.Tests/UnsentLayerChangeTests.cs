using System.Net;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;

namespace Honua.Console.Shell.Tests;

public sealed class UnsentLayerChangeTests
{
    private const int LayerId = 1;

    private const string StoredFields = """
        { "success": true, "data": { "layerId": 1, "fields": [ { "name": "status", "type": "String", "alias": "Status" } ] } }
        """;

    private static readonly Dictionary<string, Func<LayerOperations, Task<Answer>>> Changes = new()
    {
        ["field"] = async layer => Of(await layer.Fields.SetFieldsConfigurationAsync(LayerId, [new() { FieldName = "status", Alias = "State" }])),
        ["filter"] = async layer => Of(await layer.Filter.SaveFilterAsync(LayerId, new("status = 2", "arcgis-sql"))),
        ["filter removal"] = async layer => Of(await layer.Filter.ClearFilterAsync(LayerId)),
        ["relationships"] = async layer => Of(await layer.Relationships.SetRelationshipsAsync(LayerId, [])),
        ["editing"] = async layer => Of(await layer.Settings.SetEditingAsync(Settings with { AllowCreate = true })),
        ["scale"] = async layer => Of(await layer.Settings.SetEditingAsync(Settings with { MinScale = 5000 })),
        ["publish"] = async layer => Of(await layer.Publish.PublishAsync(Table)),
        ["file import"] = async layer => Of(await layer.Import.ImportAsync(Parcels)),
    };

    public static TheoryData<string> Names => [.. Changes.Keys];

    private static ConsoleLayerEditingChange Settings => new() { ServiceName = "city", ServiceLayerIndex = ServiceLayerIndex.From(0) };

    private static ServiceLayerPublishCommand Table =>
        new() { ConnectionId = "main", Schema = "public", Table = "parcels", LayerName = "Parcels", ServiceName = "city", AuthorityBinding = "session" };

    private static ConsoleFileImportCommand Parcels =>
        new() { FileContent = [1], FileName = "parcels.geojson", TableName = "parcels", AuthorityBinding = "session" };

    [Theory]
    [MemberData(nameof(Names))]
    public async Task AChangeThatWasNotSentIsShownAsFailedWithItsReason(string change)
    {
        var answer = await SendAsync(change, request => request.Options.Set(ConsoleWriteOutcome.NotSent, true));

        Assert.NotEqual(ConsoleWriteOutcome.UnverifiedState, answer.State);
        Assert.Equal("The request was not sent. The session changed.", answer.Detail);
        Assert.False(answer.IsOpen);
    }

    [Theory]
    [MemberData(nameof(Names))]
    public async Task AChangeWithoutAnAnswerIsNotConfirmed(string change)
    {
        var answer = await SendAsync(change, _ => { });

        Assert.Equal(ConsoleWriteOutcome.UnverifiedState, answer.State);
        Assert.True(answer.IsOpen);
    }

    private static Task<Answer> SendAsync(string change, Action<HttpRequestMessage> beforeTheFailure)
    {
        var client = new HttpClient(new DelegateHttpHandler((request, _) =>
        {
            if (request.Method == HttpMethod.Get)
            {
                return Task.FromResult(ScriptedHttpHandler.Response(HttpStatusCode.OK, StoredFields));
            }

            beforeTheFailure(request);
            throw new HttpRequestException("The session changed.");
        }))
        { BaseAddress = new("https://honua.example/") };
        return Changes[change](new(client));
    }

    private static Answer Of(ConsoleSetDomainResult result) => new(result.State, result.Detail);

    private static Answer Of(ConsoleSetLayerFilterResult result) => new(result.State, result.Detail) { IsOpen = result.IsOutcomeOpen };

    private static Answer Of(ConsoleSetRelationshipsResult result) => new(result.State, result.Detail);

    private static Answer Of(ConsoleSetLayerMetadataResult result) => new(result.State, result.Detail);

    private static Answer Of(ServiceLayerPublishResult result) => new(result.State, result.Detail);

    private static Answer Of(ConsoleFileImportResult result) => new(result.State, result.Detail) { IsOpen = result.RequiresReconciliation };

    private sealed record Answer(string? State, string? Detail)
    {
        public bool IsOpen { get; init; } = State == ConsoleWriteOutcome.UnverifiedState;
    }

    private sealed class LayerOperations(HttpClient client)
    {
        private readonly HonuaAdminOperateHttpClient _admin = new(client, new HonuaAdminOperateClientOptions(client.BaseAddress!));

        public HonuaServerConsoleLayerFieldsOperation Fields => new(_admin, client);

        public HonuaServerConsoleLayerFilterOperation Filter => new(_admin);

        public HonuaServerConsoleLayerRelationshipsOperation Relationships => new(_admin);

        public HonuaServerConsoleLayerMetadataOperation Settings => new(_admin, client);

        public HonuaServerServiceLayerPublishOperation Publish => new(_admin, new SameSession());

        public HonuaServerConsoleFileImportOperation Import => new(_admin, new SameSession());
    }

    private sealed class SameSession : IConsoleAuthorityBindingValidator
    {
        public Task<bool> IsCurrentAsync(string binding, CancellationToken cancellationToken = default) => Task.FromResult(true);
    }
}
