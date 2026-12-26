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
    public async Task ANewLabelTurnsAStoredTextIntoTrue() =>
        Assert.Equal("true", await SentCodeAsync(StoredFields.Replace("\"code\": true", "\"code\": \"true\"", StringComparison.Ordinal), "true"));

    [Theory]
    [InlineData("1609459200000", "1609459200000")]
    [InlineData("\"2021-01-01\"", "2021-01-01")]
    public async Task ANewLabelKeepsTheStoredCodeOfADate(string stored, string shown)
    {
        var storedFields = StoredFields
            .Replace("\"Boolean\"", "\"DateTime\"", StringComparison.Ordinal)
            .Replace("\"code\": true", $"\"code\": {stored}", StringComparison.Ordinal);

        Assert.Equal(stored, await SentCodeAsync(storedFields, shown));
    }

    private static async Task<string> SentCodeAsync(string storedFields, string shownCode)
    {
        var server = new FieldsServer { Stored = storedFields };
        using var operation = Operation(server.Handler);
        await operation.SetDomainAsync(LayerId, new()
        {
            FieldName = "active",
            DomainName = "flags",
            Kind = ConsoleDomainKind.CodedValue,
            CodedValues = [new(shownCode, "New label")],
        });
        return server.Body!["fields"]![0]!["domain"]!["codedValues"]![0]!["code"]!.ToJsonString();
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
    public async Task AFieldSaveWithoutAnAnswerIsNotShownAsNotSent()
    {
        using var operation = Operation(new DelegateHttpHandler((request, _) => request.Method == HttpMethod.Put
            ? throw new HttpRequestException("The connection was closed.")
            : Task.FromResult(ScriptedHttpHandler.Response(HttpStatusCode.OK, StoredFields))));

        var result = await operation.SetFieldsConfigurationAsync(LayerId, [new() { FieldName = "active", Alias = "In use" }]);

        Assert.Equal(ConsoleWriteOutcome.UnverifiedState, result.State);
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

    [Fact]
    public void ADomainIsNotEditedFromAListThatIsOutOfDate()
    {
        var fields = new FakeFieldsOperation(OneField());
        using var context = Context(fields);
        var panel = Render(context);
        fields.FailsReads = true;

        SaveOneCode(panel);

        Assert.True(panel.Find("[data-field-domain-edit]").HasAttribute("disabled"));
        Assert.False(panel.Find("[data-field-alias]").HasAttribute("disabled"));

        fields.FailsReads = false;
        panel.Find("[data-fields-read-again]").Click();

        Assert.Empty(panel.FindAll("[data-fields-reread-failed]"));
        panel.Find("[data-field-domain-edit]").Click();
        Assert.Equal("7", panel.Find("[data-coded-code]").GetAttribute("value"));
    }

    [Fact]
    public void AnUnansweredDomainSaveIsNotRepeatedBeforeTheFieldsAreRead()
    {
        var fields = new FakeFieldsOperation(OneField()) { LosesAnswers = true };
        using var context = Context(fields);
        var panel = Render(context);
        fields.FailsReads = true;
        SaveOneCode(panel);

        panel.Find("[data-domain-save]").Click();

        Assert.Single(fields.DomainUpdates);
        Assert.Contains("could not be read again", panel.Find("[data-domain-modal-result]").TextContent, StringComparison.Ordinal);

        fields.FailsReads = fields.LosesAnswers = false;
        panel.Find("[data-domain-save]").Click();
        Assert.Contains("have now been read again", panel.Find("[data-domain-modal-result]").TextContent, StringComparison.Ordinal);
        Assert.Equal("7", panel.Find("[data-coded-code]").GetAttribute("value"));
        panel.Find("[data-domain-save]").Click();

        Assert.Equal(2, fields.DomainUpdates.Count);
    }

    [Fact]
    public void RevertingADefaultValueWhoseSaveWasNotAnsweredIsSent()
    {
        var fields = new FakeFieldsOperation(OneField()) { LosesAnswers = true };
        using var context = Context(fields);
        var panel = Render(context);
        panel.Find("[data-field-domain-edit]").Click();
        panel.Find("[data-domain-default-value]").Input("5");
        panel.Find("[data-domain-save]").Click();

        panel.Find("[data-domain-default-value]").Input("");
        panel.Find("[data-domain-save]").Click();

        Assert.Equal([ConsoleDefaultValueIntent.Set, ConsoleDefaultValueIntent.Clear], fields.DomainUpdates.Select(update => update.DefaultValueIntent));
    }

    [Fact]
    public void RevertingAnAliasWhoseSaveWasNotAnsweredIsSent()
    {
        var fields = new FakeFieldsOperation(OneField()) { LosesAnswers = true };
        using var context = Context(fields);
        var panel = Render(context);
        SaveAlias(panel, "State");
        Assert.Contains("have been read again since", panel.Find("[data-field-result]").TextContent, StringComparison.Ordinal);

        SaveAlias(panel, "Status");

        Assert.Equal(["State", "Status"], fields.BatchUpdates.Select(changes => Assert.Single(changes).Alias));
    }

    [Fact]
    public void AfterAnUnansweredAliasSaveNothingIsSentUntilTheFieldsAreRead()
    {
        var fields = new FakeFieldsOperation(OneField()) { LosesAnswers = true };
        using var context = Context(fields);
        var panel = Render(context);
        fields.FailsReads = true;
        SaveAlias(panel, "State");
        panel.Find("[data-field-alias]").Input("Status");
        Assert.True(panel.Find("[data-fields-save-all]").HasAttribute("disabled"));

        fields.FailsReads = false;
        panel.Find("[data-fields-read-again]").Click();
        panel.Find("[data-fields-save-all]").Click();

        Assert.Equal(["State", "Status"], fields.BatchUpdates.Select(changes => Assert.Single(changes).Alias));
    }

    private static void SaveAlias(IRenderedComponent<LayerFieldsAndFilterPanel> panel, string alias)
    {
        panel.Find("[data-field-alias]").Input(alias);
        panel.Find("[data-fields-save-all]").Click();
    }

    [Fact]
    public void AFilterWhoseSaveWasNotAnsweredCanBeCleared()
    {
        var filter = new FakeFilterOperation { LosesAnswers = true, FailsReads = false };
        using var context = Context(new FakeFieldsOperation(OneField()));
        context.Services.AddSingleton<IConsoleLayerFilterOperation>(filter);
        var panel = Render(context);
        panel.Find("[data-filter-expression]").Input("status = 1");
        filter.FailsReads = true;

        panel.Find("[data-filter-save]").Click();

        Assert.Equal("status = 1", panel.Find("[data-filter-expression]").GetAttribute("value"));
        Assert.Equal("Not confirmed", panel.Find("[data-filter-current]").TextContent.Trim());

        Assert.False(panel.Find("[data-filter-clear]").HasAttribute("disabled"));
        panel.Find("[data-filter-clear]").Click();
        panel.Find("[data-console-confirm-accept]").Click();

        panel.WaitForAssertion(() => Assert.Equal("No filter", panel.Find("[data-filter-current]").TextContent.Trim()));
        Assert.Equal(1, filter.ClearCalls);
    }

    private static void SaveOneCode(IRenderedComponent<LayerFieldsAndFilterPanel> panel)
    {
        panel.Find("[data-field-domain-edit]").Click();
        panel.Find("[data-domain-type]").Change(nameof(ConsoleDomainKind.CodedValue));
        panel.Find("[data-coded-code]").Input("7");
        panel.Find("[data-domain-save]").Click();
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
        context.JSInterop.SetupModule("./_content/Honua.Console.Shell/console-overlay-focus.js").Mode = JSRuntimeMode.Loose;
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
            return ScriptedHttpHandler.Response(HttpStatusCode.OK, Stored);
        });

        public string Stored { get; init; } = StoredFields;

        public DelegateHttpHandler Handler { get; }

        public JsonNode? Body { get; private set; }
    }
}
