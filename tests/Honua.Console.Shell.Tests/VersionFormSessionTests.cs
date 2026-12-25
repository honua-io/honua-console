using Bunit;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Pages;
using static Honua.Console.Shell.Tests.VersionPages;

namespace Honua.Console.Shell.Tests;

public sealed class VersionFormSessionTests
{
    private const string TwoConflicts = """
        { "success": true, "hasConflicts": true, "conflicts": [
          { "layerId": 3, "objectId": 42, "conflictType": "attribute", "fieldDiffs": [ { "name": "owner", "base": "a", "default": "b", "version": "c" } ] },
          { "layerId": 3, "objectId": 43, "conflictType": "attribute", "fieldDiffs": [ { "name": "owner", "base": "a", "default": "b", "version": "c" } ] } ] }
        """;

    private const string SecondConflict = """
        { "success": true, "hasConflicts": true, "conflicts": [
          { "layerId": 3, "objectId": 43, "conflictType": "attribute", "fieldDiffs": [ { "name": "owner", "base": "a", "default": "b", "version": "c" } ] } ] }
        """;

    [Theory]
    [InlineData(PublicVersion)]
    [InlineData(Refusal)]
    public void ASaveCancelledWhileTheVersionsAreReadIsNotSent(string answer)
    {
        var server = new VersionServer();
        TaskCompletionSource<string>? read = null;
        using var context = Context(path => read is null ? Task.FromResult(server.Answer(path)) : read.Task, server.Sent);
        var page = LoadVersions(context);
        page.Find("[data-alter]").Click();
        server.Stored = Refusal;
        SaveAccess(page, "public");
        page.WaitForElement("[data-versions-reread-failed]");
        read = new();
        SaveAccess(page, "private");

        page.Find("[data-cancel-alter]").Click();
        page.Find("[data-version-name]").Input("Next");
        read.SetResult(answer);

        page.WaitForAssertion(() => Assert.False(page.Find("[data-submit-version]").HasAttribute("disabled")));
        Assert.Single(server.Sent);
        Assert.Equal("Next", page.Find("[data-version-name]").GetAttribute("value"));
        Assert.Empty(page.FindAll("[data-version-not-sent]"));
    }

    [Theory]
    [InlineData("Half a na")]
    [InlineData("")]
    public void ANameTypedWhileTheVersionsAreReadIsNotSent(string typed)
    {
        var server = new VersionServer();
        TaskCompletionSource<string>? read = null;
        using var context = Context(path => read is null ? Task.FromResult(server.Answer(path)) : read.Task, server.Sent);
        var page = LoadVersions(context);
        page.Find("[data-alter]").Click();
        server.Stored = Refusal;
        SaveAccess(page, "public");
        page.WaitForElement("[data-versions-reread-failed]");
        read = new();
        SaveAccess(page, "private");

        page.Find("[data-version-name]").Input(typed);
        read.SetResult(PublicVersion);

        page.WaitForAssertion(() => Assert.Equal(
            "Nothing was sent. The form changed while the versions were read. Save again.",
            page.Find("[data-version-not-sent]").TextContent));
        Assert.Single(server.Sent);
        Assert.Equal(typed, page.Find("[data-version-name]").GetAttribute("value"));
    }

    [Fact]
    public void AConflictKeepsItsOwnControlsWhenAnotherOneIsGone()
    {
        var conflicts = TwoConflicts;
        using var context = Context(_ => conflicts);
        var page = context.Render<OperateVersionConflictsPage>(parameters => parameters.Add(p => p.ServiceId, "parcels").Add(p => p.VersionGuid, "review"));
        page.WaitForElement("[data-conflict]");
        var second = page.FindComponents<VersionConflictDiff>()[1].Instance;

        conflicts = SecondConflict;
        page.Find("[data-refresh-conflicts]").Click();

        page.WaitForAssertion(() => Assert.Same(second, page.FindComponents<VersionConflictDiff>().Single().Instance));
    }
}
