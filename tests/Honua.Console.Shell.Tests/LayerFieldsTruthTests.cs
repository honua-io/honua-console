using System.Net;
using System.Text.Json.Nodes;
using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Components.Operate;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Tests;

public sealed class LayerFieldsTruthTests
{
    private const int LayerId = 42;

    private const string StoredFields = """
        { "success": true, "data": { "layerId": 42, "fields": [
            { "name": "active", "type": "Boolean", "alias": "Active", "hidden": true,
              "domain": { "type": "codedValue", "name": "flags", "codedValues": [ { "code": true, "name": "Yes" }, { "code": false, "name": "No" } ] } } ] } }
        """;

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

    [Fact]
    public void ColumnsThatAreNotPublishedAreShownAsAWarning()
    {
        var fields = new FakeFieldsOperation(OneField())
        {
            SyncResult = new() { Succeeded = true, State = "Synced", Detail = "Named.", UnpublishedSourceColumns = ["owner"] },
        };
        using var context = Context(fields);
        var panel = Render(context);

        panel.Find("[data-fields-sync]").Click();

        Assert.Contains("console-state-warning", panel.WaitForElement("[data-fields-sync-result]").ClassList);
    }

    [Fact]
    public async Task ANewLabelKeepsTrueAndFalseCodes()
    {
        var saved = await SaveCodesAsync(new ConsoleCodedValue("true", "In use"), new ConsoleCodedValue("False", "Retired"));

        var codes = saved.Body!["fields"]![0]!["domain"]!["codedValues"]!.AsArray();
        Assert.Equal(["true", "false"], codes.Select(value => value!["code"]!.ToJsonString()));
        Assert.Equal(["In use", "Retired"], codes.Select(value => (string)value!["name"]!));
    }

    [Fact]
    public async Task ACodeThatIsNotTrueOrFalseIsRefusedForATrueFalseField()
    {
        var saved = await SaveCodesAsync(new ConsoleCodedValue("1", "Yes"));

        Assert.False(saved.Result.Succeeded);
        Assert.Equal("Every code for true/false field 'active' must be true or false.", saved.Result.Detail);
        Assert.Null(saved.Body);
    }

    [Fact]
    public async Task AVisibilityChangeSendsTheAliasThatIsStoredNow()
    {
        var server = new FieldsServer();
        using var operation = Operation(server.Handler);

        await operation.SetFieldsConfigurationAsync(LayerId, [new() { FieldName = "active", AliasChanged = false, Alias = "read earlier", Hidden = false }]);

        var sent = server.Body!["fields"]![0]!;
        Assert.Equal("Active", (string)sent["alias"]!);
        Assert.False((bool)sent["hidden"]!);
    }

    [Fact]
    public void OnlyTheChangedPartOfAFieldIsSubmitted()
    {
        var fields = new FakeFieldsOperation(OneField());
        using var context = Context(fields);
        var panel = Render(context);

        panel.Find("[data-field-alias]").Input("State");
        panel.Find("[data-fields-save-all]").Click();

        var change = Assert.Single(Assert.Single(fields.BatchUpdates));
        Assert.True(change.AliasChanged);
        Assert.Null(change.Hidden);
    }

    [Fact]
    public void AFailedReadAfterASaveKeepsTheFieldsAndTheAnswer()
    {
        var fields = new FakeFieldsOperation(OneField());
        using var context = Context(fields);
        var unsaved = -1;
        var panel = Render(context, count => unsaved = count);
        panel.Find("[data-field-alias]").Input("State");
        fields.FailsReads = true;

        panel.Find("[data-fields-save-all]").Click();

        Assert.NotNull(panel.WaitForElement("[data-field-result]"));
        Assert.Contains("could not be read again", panel.Find("[data-fields-reread-failed]").TextContent, StringComparison.Ordinal);
        Assert.Equal("State", panel.Find("[data-field-alias]").GetAttribute("value"));
        Assert.Equal(0, unsaved);
    }

    [Fact]
    public void AFailedReadAfterAFilterSaveKeepsTheFilterAndTheAnswer()
    {
        var filter = new FakeFilterOperation();
        using var context = Context(new FakeFieldsOperation(OneField()));
        context.Services.AddSingleton<IConsoleLayerFilterOperation>(filter);
        var panel = Render(context);
        panel.Find("[data-filter-expression]").Input("status = 1");
        filter.FailsReads = true;

        panel.Find("[data-filter-save]").Click();

        Assert.NotNull(panel.WaitForElement("[data-filter-result]"));
        Assert.Equal("status = 1", panel.Find("[data-filter-expression]").GetAttribute("value"));
        Assert.Contains("Active", panel.Find("[data-filter-current]").TextContent, StringComparison.Ordinal);
    }

    private static async Task<(ConsoleSetDomainResult Result, JsonNode? Body)> SaveCodesAsync(params ConsoleCodedValue[] codes)
    {
        var server = new FieldsServer();
        using var operation = Operation(server.Handler);
        var result = await operation.SetDomainAsync(LayerId, new()
        {
            FieldName = "active",
            DomainName = "flags",
            Kind = ConsoleDomainKind.CodedValue,
            CodedValues = codes,
        });
        return (result, server.Body);
    }

    private static async Task<ConsoleSyncSchemaResult> SyncAsync(HttpMessageHandler handler)
    {
        using var operation = Operation(handler);
        return await operation.SyncSchemaAsync(LayerId);
    }

    private static HonuaServerConsoleLayerFieldsOperation Operation(HttpMessageHandler handler)
    {
        var address = new Uri("https://honua.example/");
        var client = new HttpClient(handler) { BaseAddress = address };
        return new(new HonuaAdminOperateHttpClient(client, new HonuaAdminOperateClientOptions(address)), client);
    }

    private static ConsoleLayerFields OneField() => new()
    {
        Bound = true,
        LayerId = LayerId,
        Fields = [new() { Name = "status", Type = "String", Alias = "Status" }],
    };

    private static BunitContext Context(FakeFieldsOperation fields)
    {
        var context = new BunitContext();
        context.JSInterop.SetupModule("./_content/Honua.Console.Shell/console-confirm-dialog.js").Mode = JSRuntimeMode.Loose;
        context.Services.AddSingleton<IConsoleLayerFieldsOperation>(fields);
        return context;
    }

    private static IRenderedComponent<LayerFieldsAndFilterPanel> Render(BunitContext context, Action<int>? unsavedCountChanged = null)
    {
        var panel = context.Render<LayerFieldsAndFilterPanel>(parameters => parameters
            .Add(component => component.LayerId, LayerId)
            .Add(component => component.UnsavedCountChanged, unsavedCountChanged ?? (_ => { })));
        panel.WaitForElement("[data-field-row]");
        return panel;
    }

    private sealed class FieldsServer
    {
        public FieldsServer() => Handler = new DelegateHttpHandler(async (request, _) =>
        {
            if (request.Method == HttpMethod.Put) Body = JsonNode.Parse(await request.Content!.ReadAsStringAsync());
            return ScriptedHttpHandler.Response(HttpStatusCode.OK, StoredFields);
        });

        public DelegateHttpHandler Handler { get; }

        public JsonNode? Body { get; private set; }
    }
}
