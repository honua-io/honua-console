using System.Net;
using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Honua.Console.TestSupport;

namespace Honua.Console.Shell.Tests;

public sealed class LayerRelationshipsServerAnswerTests
{
    private static readonly ConsoleLayerRelationship Owners = StoredRelationships.Owners;

    [Fact]
    public void ANewRelationshipIsSavedWithoutANotice()
    {
        using var page = new RelationshipsPage();
        page.AddRow("permits");

        page.Save();

        page.AssertHasNoListChange();
        Assert.Equal(0, page.UnsavedCount);
    }

    [Fact]
    public void ANewRelationshipWhoseSaveWasNotAnsweredIsReadWithoutANotice()
    {
        using var page = new RelationshipsPage();
        page.AddRow("permits");
        page.Server.LosesAnswers = true;

        page.Save();

        page.AssertHasNoListChange();
        Assert.Equal(0, page.UnsavedCount);
    }

    [Fact]
    public void AfterANewRelationshipWasSavedButNotReadAgainTheNextEditIsSent()
    {
        using var page = new RelationshipsPage();
        page.AddRow("permits");
        page.Server.LosesReadsAfterSave = true;
        page.Save();
        page.Server.LosesReadsAfterSave = page.Server.FailsReads = false;

        page.RenameLast("building permits");
        page.Save();

        page.AssertHasNoListChange();
        Assert.Equal(["owners", "building permits"], page.Server.Saved[1].Select(relationship => relationship.Name));
    }

    [Fact]
    public void AnotherIdOfTheRelatedLayerIsReplacedByTheOneTheServerKeeps()
    {
        using var page = new RelationshipsPage();
        page.Server.PrimaryLayerIds[6] = 9;
        page.Panel.Find("[data-rel-related]").Change("__custom__");
        page.Panel.Find("[data-rel-related-custom]").Change("6");

        page.Save();

        page.AssertHasNoListChange();
        Assert.Equal(0, page.UnsavedCount);
        Assert.Equal("9", page.Panel.Find("[data-rel-related-custom]").GetAttribute("value"));
    }

    public static TheoryData<ConsoleLayerRelationship[]?> IncompleteLists => new() { null, Array.Empty<ConsoleLayerRelationship>() };

    [Theory]
    [MemberData(nameof(IncompleteLists))]
    public void ASaveAnsweredWithoutTheFullListKeepsTheRows(ConsoleLayerRelationship[]? answered)
    {
        using var page = new RelationshipsPage();
        page.AddRow("permits");
        page.Server.AnsweredList = _ => answered;
        page.Server.LosesReadsAfterSave = true;

        page.Save();

        Assert.Equal(["owners", "permits"], page.Names);
        page.AssertHasNoListChange();
        Assert.Equal(0, page.UnsavedCount);
    }

    [Fact]
    public void AnAnsweredListOfAnotherLengthIsShownAsAChange()
    {
        using var page = new RelationshipsPage();
        page.Server.AnsweredList = saved => page.Server.Stored = [.. saved, StoredRelationships.Permits];
        page.Rename("renamed");

        page.Save();

        AssertShowsAddedPermits(page);
    }

    [Fact]
    public void AnAnsweredListOfAnotherLengthIsShownWhenItCannotBeReadAgain()
    {
        using var page = new RelationshipsPage();
        page.Server.AnsweredList = saved => [.. saved, StoredRelationships.Permits];
        page.Server.LosesReadsAfterSave = true;
        page.Rename("renamed");

        page.Save();

        AssertShowsAddedPermits(page);
    }

    [Fact]
    public void AnAnsweredListWithAnotherRowIsShownAsAChange()
    {
        using var page = new RelationshipsPage();
        page.Server.AnsweredList = _ => [StoredRelationships.Permits];
        page.Server.LosesReadsAfterSave = true;
        page.Rename("renamed");

        page.Save();

        Assert.Contains("renamed", page.ListChange, StringComparison.Ordinal);
        Assert.Equal(["permits"], page.Names);
    }

    [Fact]
    public void TheFieldsOfTheLayerTheServerKeepsAreOffered()
    {
        using var page = new RelationshipsPage(new LayerFieldsOnlyFor(9), Owners);

        SaveARelatedLayerTheServerReplaces(page);

        Assert.Contains(page.Panel.FindAll("[data-rel-destination] option"), option => option.TextContent == "parcel");
    }

    [Fact]
    public void TheFieldsOfTheLayerTheServerAnsweredAreOfferedWhenTheListCannotBeReadAgain()
    {
        using var page = new RelationshipsPage(new LayerFieldsOnlyFor(9), Owners);
        page.Server.LosesReadsAfterSave = true;

        SaveARelatedLayerTheServerReplaces(page);

        Assert.Contains(page.Panel.FindAll("[data-rel-destination] option"), option => option.TextContent == "parcel");
    }

    [Fact]
    public void ASaveDoesNotWaitForTheFieldsOfRelatedLayers()
    {
        var fields = new LayerFieldsOnlyFor(9);
        using var page = new RelationshipsPage(fields, Owners);
        page.Rename("renamed");
        fields.HeldRead = new();

        page.Panel.Find("[data-rel-save]").Click();

        page.Panel.WaitForAssertion(() => Assert.Single(page.Server.Saved));
        Assert.False(fields.HeldRead.Task.IsCompleted);
        fields.HeldRead.SetResult();
    }

    private static void SaveARelatedLayerTheServerReplaces(RelationshipsPage page)
    {
        page.Server.PrimaryLayerIds[6] = 9;
        page.Panel.Find("[data-rel-related]").Change("__custom__");
        page.Panel.Find("[data-rel-related-custom]").Change("6");
        Assert.Empty(page.Panel.FindAll("[data-rel-destination] option"));

        page.Save();
    }

    [Fact]
    public void EditsDuringTheSendStayUnsavedWhenTheAnsweredListIsTakenOver()
    {
        using var page = new RelationshipsPage();
        page.AddRow("permits");
        page.Server.PrimaryLayerIds[6] = 9;
        page.Panel.Find("[data-rel-related]").Change("__custom__");
        page.Panel.Find("[data-rel-related-custom]").Change("6");
        var answer = page.Server.HeldAnswer = new();
        page.Panel.Find("[data-rel-save]").Click();

        page.Rename("current owners");
        page.RenameLast("building permits");
        page.Server.HeldAnswer = null;
        answer.SetResult();

        page.Panel.WaitForElement("[data-relationships-result]");
        page.AssertHasNoListChange();
        Assert.Equal(["current owners", "building permits"], page.Names);
        Assert.Equal("9", page.Panel.Find("[data-rel-related-custom]").GetAttribute("value"));
        Assert.Equal(2, page.UnsavedCount);

        page.Save();

        Assert.Equal(["current owners", "building permits"], page.Server.Saved[1].Select(relationship => relationship.Name));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("<html></html>")]
    public async Task ASuccessWithoutAReadableAnswerIsNotASavedList(string body)
    {
        var operation = Operation((_, _) => Task.FromResult(ScriptedHttpHandler.Response(HttpStatusCode.OK, body)));

        var result = await operation.SetRelationshipsAsync(5, [Owners]);

        Assert.False(result.Succeeded);
        Assert.Equal(ConsoleWriteOutcome.UnverifiedState, result.State);
        Assert.Null(result.Stored);
    }

    [Fact]
    public void AnEditOfANewRowStaysWhenItsUnansweredSaveIsStoredLate()
    {
        using var page = new RelationshipsPage();
        page.AddRow("permits");
        page.Server.LosesAnswers = page.Server.StoresNothing = true;
        page.Save();
        page.Server.LosesAnswers = page.Server.StoresNothing = false;
        page.Server.Stored = page.Server.AsStored(page.Server.Saved[0]);

        page.RenameLast("building permits");
        page.Save();

        Assert.Single(page.Server.Saved);
        Assert.Equal(["owners", "building permits"], page.Names);

        page.Save();

        Assert.Equal(["owners", "building permits"], page.Server.Saved[1].Select(relationship => relationship.Name));
    }

    [Fact]
    public void ASaveIsNotSentAfterAnotherLayerWasOpened()
    {
        using var page = new RelationshipsPage();
        page.Rename("renamed");
        var read = page.Server.HeldRead = new();
        page.Panel.Find("[data-rel-save]").Click();
        page.Server.HeldRead = null;

        page.OpenLayer(8);
        read.SetResult();

        page.Panel.WaitForAssertion(() => Assert.False(page.Panel.Find("[data-rel-save]").HasAttribute("disabled")));
        Assert.Empty(page.Server.Saved);
        Assert.Equal(["owners"], page.Names);
        Assert.Equal(0, page.UnsavedCount);
    }

    [Theory]
    [InlineData(HttpStatusCode.RequestTimeout)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.GatewayTimeout)]
    [InlineData(null)]
    public async Task ASaveWithoutAnAnswerOfTheServerIsNotConfirmed(HttpStatusCode? status)
    {
        var operation = Operation((_, _) => status is { } answered
            ? Task.FromResult(ScriptedHttpHandler.Response(answered, "<html>The gateway did not answer.</html>"))
            : throw new HttpRequestException("The connection was closed."));

        var result = await operation.SetRelationshipsAsync(5, [Owners]);

        Assert.False(result.Succeeded);
        Assert.Equal(ConsoleWriteOutcome.UnverifiedState, result.State);
    }

    [Fact]
    public async Task ARefusedSaveIsNotCalledUnconfirmed()
    {
        const string Refusal = """{ "success": false, "message": "Relationship 'rel-1' role must be origin or destination." }""";
        var operation = Operation((_, _) => Task.FromResult(ScriptedHttpHandler.Response(HttpStatusCode.BadRequest, Refusal)));

        var result = await operation.SetRelationshipsAsync(5, [Owners]);

        Assert.False(result.Succeeded);
        Assert.NotEqual(ConsoleWriteOutcome.UnverifiedState, result.State);
        Assert.Contains("role must be origin or destination", result.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheSavedListIsTheOneTheServerAnswered()
    {
        const string Saved = """
            { "success": true, "data": { "layerId": 5, "relationships": [ { "id": "rel-1", "name": "owners", "relatedStorageLayerId": 9, "composite": false } ] } }
            """;
        var operation = Operation((_, _) => Task.FromResult(ScriptedHttpHandler.Response(HttpStatusCode.OK, Saved)));

        var result = await operation.SetRelationshipsAsync(5, [Owners]);

        Assert.Equal(9, Assert.Single(result.Stored!).RelatedLayerId);
    }

    private sealed class LayerFieldsOnlyFor(int layerId) : FakeFieldsOperation(new() { Bound = true, Fields = [new() { Name = "parcel", Type = "string" }] }), IConsoleLayerFieldsOperation
    {
        // While set, reads of the fields wait for it.
        public TaskCompletionSource? HeldRead { get; set; }

        async Task<ConsoleLayerFields> IConsoleLayerFieldsOperation.GetFieldsAsync(int requested, CancellationToken cancellationToken)
        {
            if (HeldRead is { } held) await held.Task;
            return requested == layerId ? await GetFieldsAsync(requested, cancellationToken) : ConsoleLayerFields.Unbound("No fields.");
        }
    }

    private static void AssertShowsAddedPermits(RelationshipsPage page)
    {
        Assert.NotEmpty(page.ListChange);
        Assert.Equal("New in the stored list.", page.RowChange);
        Assert.Equal(["renamed", "permits"], page.Names);
        Assert.Equal(0, page.UnsavedCount);
    }

    private static HonuaServerConsoleLayerRelationshipsOperation Operation(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> answer)
    {
        var address = new Uri("https://honua.test");
        var client = new HttpClient(new DelegateHttpHandler(answer)) { BaseAddress = address };
        return new(new HonuaAdminOperateHttpClient(client, new HonuaAdminOperateClientOptions(address, "test-key")));
    }
}
