using System.Net;
using Honua.Console.Shell.Services;

namespace Honua.Console.IntegrationTests;

// The server can store a draft update whose answer never arrives, and then refuses the revision the page still names.
public sealed class StudioFormLostSaveTests
{
    [Fact]
    public async Task Save_AfterASaveWhoseAnswerWasLost_SavesTheNextEdits()
    {
        var server = new DraftStoreServer { LoseNextSaveAnswer = true };
        server.Store("form-1", "As opened");
        var source = new HonuaServerStudioFormPackageDataSource(server.Forms());
        var state = (await source.LoadAsync("form-1")).State!;
        state.Title = "First edit";

        Assert.False((await source.SaveDraftAsync(state)).Succeeded);
        Assert.Equal("First edit", server.Version("form-1", 1).Package.Title);
        state.Title = "Second edit";
        var next = await source.SaveDraftAsync(state);

        Assert.Equal((true, "Saved draft version 1. Validate before publishing."), (next.Succeeded, next.Message));
        Assert.Equal("Second edit", server.Version("form-1", 1).Package.Title);
    }

    [Fact]
    public async Task Save_ChangedElsewhereAfterALostAnswer_IsRefused()
    {
        var server = new DraftStoreServer { LoseNextSaveAnswer = true };
        server.Store("form-1", "As opened");
        var source = new HonuaServerStudioFormPackageDataSource(server.Forms());
        var state = (await source.LoadAsync("form-1")).State!;
        state.Title = "First edit";
        await source.SaveDraftAsync(state);
        server.SaveElsewhere(server.Version("form-1", 1), "Changed elsewhere");

        var refused = await source.SaveDraftAsync(state);

        Assert.False(refused.Succeeded);
        Assert.Equal("Changed elsewhere", server.Version("form-1", 1).Package.Title);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.NotImplemented)]
    public async Task Save_AfterARefusedSave_NeedsNoCheckOfTheStoredDraft(HttpStatusCode refusal)
    {
        var server = new DraftStoreServer { NextSaveRefusal = refusal };
        server.Store("form-1", "As opened");
        var source = new HonuaServerStudioFormPackageDataSource(server.Forms());
        var state = (await source.LoadAsync("form-1")).State!;
        state.Title = "First edit";
        Assert.False((await source.SaveDraftAsync(state)).Succeeded);
        server.RefusedVersion = 1;

        var next = await source.SaveDraftAsync(state);

        Assert.True(next.Succeeded, next.Message);
        Assert.Equal("First edit", server.Version("form-1", 1).Package.Title);
    }

    [Fact]
    public async Task Save_WhenALostSaveCannotBeChecked_SavesNothing()
    {
        var server = new DraftStoreServer { LoseNextSaveAnswer = true };
        server.Store("form-1", "As opened");
        var source = new HonuaServerStudioFormPackageDataSource(server.Forms());
        var state = (await source.LoadAsync("form-1")).State!;
        state.Title = "First edit";
        await source.SaveDraftAsync(state);
        server.RefusedVersion = 1;
        state.Title = "Second edit";

        var refused = await source.SaveDraftAsync(state);

        Assert.False(refused.Succeeded);
        Assert.StartsWith("The draft could not be checked, so nothing was saved. ", refused.Message, StringComparison.Ordinal);
        Assert.Equal("First edit", server.Version("form-1", 1).Package.Title);
    }
}
