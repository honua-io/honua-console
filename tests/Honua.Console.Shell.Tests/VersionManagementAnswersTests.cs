using System.Net;
using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Tests;

public sealed class VersionManagementAnswersTests
{
    private const string Refusal = """{ "error": { "code": 403, "message": "You do not own this version." } }""";

    private const string OneVersion = """
        { "versions": [ { "versionGuid": "review", "versionName": "Review", "owner": "alex", "access": "private", "status": "active", "description": "Parcels" } ] }
        """;

    private const string PublicVersion = """
        { "versions": [ { "versionGuid": "review", "versionName": "Review", "owner": "alex", "access": "public", "status": "active", "description": "Parcels" } ] }
        """;

    private const string OneConflict = """
        { "success": true, "hasConflicts": true, "conflicts": [ { "layerId": 3, "objectId": 42, "conflictType": "attribute",
          "fieldDiffs": [ { "name": "owner", "base": "a", "default": "b", "version": "" } ] } ] }
        """;

    [Fact]
    public async Task AnErrorInsideASuccessfulAnswerIsNotReadAsData()
    {
        var operation = Operation(Answering(Refusal));

        var versions = await operation.ListVersionsAsync("parcels");
        var conflicts = await operation.InspectConflictsAsync("parcels", "review");
        var post = await operation.PostAsync("parcels", "review");
        var resolve = await operation.ResolveConflictsAsync("parcels", "review", [new(3, 42, "version")]);

        Assert.Equal((false, "Missing permission", "You do not own this version."), (versions.Bound, versions.State, versions.Detail));
        Assert.Equal((false, "You do not own this version."), (conflicts.Bound, conflicts.Detail));
        Assert.Equal((false, "You do not own this version."), (post.Succeeded, post.Detail));
        Assert.Equal((false, "You do not own this version."), (resolve.Operation.Succeeded, resolve.Operation.Detail));
    }

    [Theory]
    [InlineData("""{ "error": { "code": 499, "message": "Token required." } }""", "Missing permission", "Token required.")]
    [InlineData("""{ "error": { "code": 404 } }""", "Unsupported", "The Honua server does not expose the VersionManagementServer for this service.")]
    [InlineData("""{ "error": { "message": "The database is busy." } }""", "Unavailable", "The database is busy.")]
    [InlineData("{}", "Unavailable", "The Honua server did not return branch versions for this service.")]
    public async Task AListWithoutVersionsIsNotShownAsEmpty(string answer, string state, string detail)
    {
        var versions = await Operation(Answering(answer)).ListVersionsAsync("parcels");

        Assert.Equal((false, state, detail), (versions.Bound, versions.State, versions.Detail));
    }

    [Fact]
    public async Task AnInspectAnswerThatDidNotSucceedIsNotShownAsWithoutConflicts()
    {
        var conflicts = await Operation(Answering("""{ "success": false }""")).InspectConflictsAsync("parcels", "review");

        Assert.False(conflicts.Bound);
    }

    [Theory]
    [InlineData(0, 2, "Not resolved")]
    [InlineData(1, 1, "Partially resolved")]
    public async Task FewerResolvedConflictsThanSentIsNotASuccess(int resolved, int remaining, string state)
    {
        var answer = $$"""{ "success": true, "resolved": {{resolved}}, "remaining": {{remaining}}, "canPost": false }""";

        var result = await Operation(Answering(answer)).ResolveConflictsAsync("parcels", "review", [new(3, 42, "version"), new(3, 43, "default")]);

        Assert.False(result.Operation.Succeeded);
        Assert.Equal(state, result.Operation.State);
        Assert.StartsWith($"The server resolved {resolved} of the 2 conflict(s) that were sent, and {remaining} remain.", result.Operation.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ALostAnswerToAPostIsNotShownAsNotSent()
    {
        var operation = Operation(new DelegateHttpHandler((_, _) => throw new HttpRequestException("The connection was closed.")));

        var post = await operation.PostAsync("parcels", "review");

        Assert.Equal(ConsoleWriteOutcome.UnverifiedState, post.State);
    }

    [Fact]
    public void AConflictWithADeletedRecordShowsTheValuesOfTheOtherSides()
    {
        var conflict = VersionConflictDiffBuilder.Build(new HonuaVersionConflict
        {
            LayerId = 3,
            ObjectId = 42,
            ConflictType = "updateDelete",
            BaseAttributes = """{ "name": "Hana", "area": 12.50, "note": null }""",
            VersionAttributes = """{ "name": "Hana Bay", "area": 12.50, "note": "" }""",
        });
        using var context = new BunitContext();

        var diff = context.Render<VersionConflictDiff>(parameters => parameters.Add(component => component.Conflict, conflict));

        Assert.Equal(["Record", "Present", "Deleted", "Present"], Cells(diff, "[data-record-presence]"));
        Assert.Equal(["name", "Hana", "—", "Hana Bay"], Cells(diff, "[data-field=name]"));
        Assert.Equal(["area", "12.50", "—", "12.50"], Cells(diff, "[data-field=area]"));
        Assert.Equal(["note", "∅", "—", "(empty text)"], Cells(diff, "[data-field=note]"));
    }

    [Theory]
    [InlineData("deleteUpdate", "Present", "Present", "Deleted")]
    [InlineData("duplicateInsert", "Not in base", "Present", "Present")]
    public void AConflictNamesTheSideWithoutTheRecord(string type, params string[] records)
    {
        using var context = new BunitContext();

        var diff = context.Render<VersionConflictDiff>(parameters => parameters
            .Add(component => component.Conflict, VersionConflictDiffBuilder.Build(new HonuaVersionConflict { ConflictType = type })));

        Assert.Equal(["Record", .. records], Cells(diff, "[data-record-presence]"));
        Assert.NotNull(diff.Find("[data-conflict-without-values]"));
    }

    [Fact]
    public void AnAnsweredResolveStaysWhenTheConflictsCannotBeReadAgain()
    {
        var inspections = 0;
        using var context = Context(path => path.EndsWith("/resolveConflicts", StringComparison.Ordinal)
            ? """{ "success": true, "resolved": 1, "remaining": 0, "canPost": true }"""
            : inspections++ == 0 ? OneConflict : Refusal);
        var page = context.Render<OperateVersionConflictsPage>(parameters => parameters.Add(p => p.ServiceId, "parcels").Add(p => p.VersionGuid, "review"));
        page.WaitForElement("[data-choice-version]").Change(true);

        page.Find("[data-submit-resolutions]").Click();

        Assert.Contains("You do not own this version.", page.WaitForElement("[data-conflicts-reread-failed]").TextContent, StringComparison.Ordinal);
        Assert.Contains("Resolved 1 conflict(s)", page.Find("[data-resolve-result]").TextContent, StringComparison.Ordinal);
        Assert.Single(page.FindAll("[data-conflict]"));
    }

    [Fact]
    public void ConflictsThatCouldNotBeReadAreNotShownAsAMissingBinding()
    {
        using var context = Context(_ => Refusal);

        var page = context.Render<OperateVersionConflictsPage>(parameters => parameters.Add(p => p.ServiceId, "parcels").Add(p => p.VersionGuid, "review"));

        page.WaitForAssertion(() => Assert.Contains("The conflicts could not be read", page.Markup, StringComparison.Ordinal));
        Assert.DoesNotContain("is not bound", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void AVersionWithoutListedConflictsIsNotCalledReadyToPost()
    {
        using var context = Context(_ => """{ "success": true, "hasConflicts": false, "conflicts": [] }""");

        var page = context.Render<OperateVersionConflictsPage>(parameters => parameters.Add(p => p.ServiceId, "parcels").Add(p => p.VersionGuid, "review"));

        Assert.DoesNotContain("can be posted", page.WaitForElement("[data-no-conflicts]").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void AnAlterSendsOnlyTheChangedMember()
    {
        var sent = new List<string>();
        using var context = Context(_ => OneVersion, sent);
        var page = LoadVersions(context);

        page.Find("[data-alter]").Click();
        Assert.True(page.Find("[data-submit-version]").HasAttribute("disabled"));
        page.Find("[data-version-description]").Input("Roads");
        page.Find("[data-submit-version]").Click();

        page.WaitForAssertion(() => Assert.Equal(["f=json&description=Roads"], sent));
    }

    [Fact]
    public void TheOwnerIsShownButNotOffered()
    {
        using var context = Context(_ => OneVersion);
        var page = LoadVersions(context);
        Assert.Empty(page.FindAll("[data-version-owner]"));

        page.Find("[data-alter]").Click();

        Assert.Equal("alex", page.Find("span[data-version-owner]").TextContent);
    }

    [Fact]
    public void AnAnsweredSaveStaysWhenTheVersionsCannotBeReadAgain()
    {
        var reads = 0;
        using var context = Context(path => path.EndsWith("/versions", StringComparison.Ordinal)
            ? reads++ == 0 ? OneVersion : Refusal
            : """{ "success": true, "moment": 1 }""");
        var page = LoadVersions(context);
        page.Find("[data-alter]").Click();
        page.Find("[data-version-description]").Input("Roads");

        page.Find("[data-submit-version]").Click();

        Assert.NotNull(page.WaitForElement("[data-versions-reread-failed]"));
        Assert.Contains("Updated", page.Find("[data-version-result]").TextContent, StringComparison.Ordinal);
        Assert.Single(page.FindAll("[data-version-row]"));
    }

    [Fact]
    public void RevertingAnAlterThatWasNotAnsweredIsSent()
    {
        var server = new VersionServer();
        using var context = Context(server.Answer, server.Sent);
        var page = LoadVersions(context);
        page.Find("[data-alter]").Click();
        server.Stored = PublicVersion;
        SaveAccess(page, "public");

        server.AlterAnswer = """{ "success": true, "moment": 1 }""";
        SaveAccess(page, "private");

        page.WaitForAssertion(() => Assert.Equal(["f=json&accessPermission=public", "f=json&accessPermission=private"], server.Sent));
        Assert.Contains("Updated", page.Find("[data-version-result]").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void AfterAnUnansweredAlterNothingIsSentUntilTheVersionsAreRead()
    {
        var server = new VersionServer();
        using var context = Context(server.Answer, server.Sent);
        var page = LoadVersions(context);
        page.Find("[data-alter]").Click();
        server.Stored = Refusal;
        SaveAccess(page, "public");

        SaveAccess(page, "private");

        Assert.Single(server.Sent);
        Assert.True(page.Find("[data-alter]").HasAttribute("disabled"));
        Assert.Contains(ConsoleWriteOutcome.UnverifiedDetail, page.Find("[data-version-result]").TextContent, StringComparison.Ordinal);

        server.Stored = PublicVersion;
        page.Find("[data-submit-version]").Click();

        page.WaitForAssertion(() => Assert.Equal(["f=json&accessPermission=public", "f=json&accessPermission=private"], server.Sent));
    }

    [Fact]
    public void AnAlterThatWasNotAnsweredIsComparedWithTheVersionReadAfterIt()
    {
        var server = new VersionServer();
        using var context = Context(server.Answer, server.Sent);
        var page = LoadVersions(context);
        page.Find("[data-alter]").Click();
        server.Stored = PublicVersion;

        SaveAccess(page, "public");

        page.WaitForAssertion(() => Assert.Contains("have been read again since", page.Find("[data-version-result]").TextContent, StringComparison.Ordinal));
        Assert.True(page.Find("[data-submit-version]").HasAttribute("disabled"));
    }

    [Fact]
    public void ARefusedReconcileShowsNoCounts()
    {
        using var context = Context(path => path.EndsWith("/versions", StringComparison.Ordinal) ? OneVersion : Refusal);
        var page = LoadVersions(context);

        page.Find("[data-reconcile]").Click();

        Assert.Contains("You do not own this version.", page.WaitForElement("[data-reconcile-result]").TextContent, StringComparison.Ordinal);
        Assert.Empty(page.FindAll("[data-auto-resolved]"));
    }

    private static void SaveAccess(IRenderedComponent<OperateVersionsPage> page, string access)
    {
        page.Find("[data-version-access]").Change(access);
        page.Find("[data-submit-version]").Click();
    }

    private static string[] Cells(IRenderedComponent<VersionConflictDiff> diff, string row) =>
        diff.Find(row).Children.Select(cell => cell.TextContent.Trim()).ToArray();

    private static IRenderedComponent<OperateVersionsPage> LoadVersions(BunitContext context)
    {
        var page = context.Render<OperateVersionsPage>();
        page.Find("[data-service-id-input]").Change("parcels");
        page.Find("[data-load-versions]").Click();
        page.WaitForElement("[data-version-row]");
        return page;
    }

    private static BunitContext Context(Func<string, string> answer, List<string>? sentForms = null)
    {
        var context = new BunitContext();
        context.JSInterop.SetupModule("./_content/Honua.Console.Shell/console-confirm-dialog.js").Mode = JSRuntimeMode.Loose;
        context.Services.AddSingleton<IConsoleNotificationService, ConsoleNotificationService>();
        context.Services.AddSingleton<ConsoleAgentContextRegistry>();
        context.Services.AddSingleton<IVersionManagementOperation>(Operation(new DelegateHttpHandler(async (request, _) =>
        {
            if (request.Content is { } form) sentForms?.Add(await form.ReadAsStringAsync());
            return ScriptedHttpHandler.Response(HttpStatusCode.OK, answer(request.RequestUri!.AbsolutePath));
        })));
        return context;
    }

    private static DelegateHttpHandler Answering(string answer) =>
        new((_, _) => Task.FromResult(ScriptedHttpHandler.Response(HttpStatusCode.OK, answer)));

    private static HonuaServerVersionManagementOperation Operation(HttpMessageHandler handler) =>
        new(new HonuaVersionManagementHttpClient(new HttpClient(handler), new HonuaVersionManagementClientOptions(new Uri("https://honua.example/"))));

    private sealed class VersionServer
    {
        public string Stored { get; set; } = OneVersion;

        // An empty answer does not say whether the alter was stored.
        public string AlterAnswer { get; set; } = string.Empty;

        public List<string> Sent { get; } = [];

        public string Answer(string path) => path.EndsWith("/versions", StringComparison.Ordinal) ? Stored : AlterAnswer;
    }
}
