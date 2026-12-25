using System.Net;
using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Pages;

namespace Honua.Console.IntegrationTests;

public sealed partial class StudioWorkflowEditorPageTests
{
    private const string TwoSteps = """{"nodes":[{"nodeId":"a","nodeTypeId":"process:test.echo","timeoutSeconds":9},{"nodeId":"b","nodeTypeId":"process:test.echo"}]}""";

    [Theory]
    [InlineData("unreachable")]
    [InlineData("timeout")]
    [InlineData("bad gateway")]
    [InlineData("cut")]
    public async Task Publish_AfterALostSaveAndAnUndoByHand_StoresAndPublishesWhatThePageShows(string failure)
    {
        var server = new WorkflowStoreServer(TwoSteps);
        using var ctx = EditorContext(server.Client());
        var page = ctx.Render<StudioWorkflowEditorPage>(p => p.Add(x => x.DraftId, WorkflowStoreServer.PackageId));
        TitleInput(page).Input("Title A");
        await FindButton(page, "Save draft").ClickAsync(new());
        Assert.Equal("Title A", server.Package.Name);
        var published = server.Package.Graph;
        TitleInput(page).Input("Title B");
        page.FindAll("[aria-label='Retry and failure behavior'] input")[0].Change(3);
        server.NextSaveAnswer = () => LostAnswer(failure);
        await FindButton(page, "Save draft").ClickAsync(new());
        Assert.NotEmpty(page.FindAll("[data-workflow-operation-issue]"));
        Assert.Equal("Title B", server.Package.Name);

        TitleInput(page).Input("Title A");
        page.FindAll("[aria-label='Retry and failure behavior'] input")[0].Change(1);
        await FindButton(page, "Publish").ClickAsync(new());

        Assert.Equal("Title A", server.Package.Name);
        Assert.Equal(Json(published), Json(server.Package.Graph));
        Assert.Equal(server.Versions.Count, Assert.Single(server.PublishedVersions));
        Assert.Equal(Json(published), Json(server.Versions[^1].Graph));
        Assert.False(page.FindComponent<UnsavedChangesGuard>().Instance.IsDirty);
    }

    private static HttpResponseMessage LostAnswer(string failure) => failure switch
    {
        "unreachable" => throw new HttpRequestException("The connection was refused."),
        "timeout" => throw new TaskCanceledException("The request timed out."),
        "bad gateway" => new HttpResponseMessage(HttpStatusCode.BadGateway),
        _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"success\":tr") }
    };
}
