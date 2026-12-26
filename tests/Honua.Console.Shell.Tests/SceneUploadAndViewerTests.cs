using System.IO.Pipelines;
using System.Net;
using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Honua.Console.TestSupport;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

namespace Honua.Console.Shell.Tests;

public sealed class SceneUploadAndViewerTests
{
    private const string Created = """
        { "sceneId": "pc-1", "tilesetUrl": "https://server.example/scenes/pc-1/tileset.json", "pointCount": 10, "tileCount": 1, "hasColor": false }
        """;

    private const string OneScene = """{ "scenes": [ { "id": "harbour", "name": "Harbour" } ] }""";

    [Theory]
    [InlineData("true", "on")]
    [InlineData("false", "off")]
    public void TheUploadSendsTheSourceCrsAndTheSignInChoice(string sent, string shown)
    {
        var body = string.Empty;
        using var context = Context(async request =>
        {
            if (request.Method == HttpMethod.Get) return Json(OneScene);
            body = await request.Content!.ReadAsStringAsync();
            return Json(Created);
        });
        var page = RenderWithFile(context);
        page.Find("[data-pointcloud-source-crs]").Change("26910");
        if (sent == "false") page.Find("[data-pointcloud-requires-auth]").Change(false);

        page.Find("[data-pointcloud-ingest-button]").Click();

        Assert.EndsWith($" {shown}.", page.WaitForElement("[data-pointcloud-sent-access]").TextContent, StringComparison.Ordinal);
        Assert.Equal("26910", FormValue(body, "sourceEpsg"));
        Assert.Equal(sent, FormValue(body, "requiresAuth"));
        Assert.True(page.Find("[data-pointcloud-requires-auth]").HasAttribute("checked"));
    }

    [Fact]
    public void AnInvalidSourceCrsIsNotSent()
    {
        var uploads = 0;
        using var context = Context(request =>
        {
            if (request.Method == HttpMethod.Post) uploads++;
            return Task.FromResult(Json(request.Method == HttpMethod.Get ? OneScene : Created));
        });
        var page = RenderWithFile(context);
        page.Find("[data-pointcloud-source-crs]").Change("26910.5");

        page.Find("[data-pointcloud-ingest-button]").Click();

        Assert.Equal("Nothing was sent. Correct the marked number fields.", page.WaitForElement("[data-pointcloud-not-sent]").TextContent);
        Assert.Equal(0, uploads);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, """{ "title": "Bad Request", "detail": "LAS_VERSION: LAS 1.5 is not supported." }""", "Invalid input", "LAS_VERSION: LAS 1.5 is not supported.")]
    [InlineData(HttpStatusCode.Conflict, """{ "detail": "The scene is already registered." }""", "Conflict", "The scene is already registered.")]
    [InlineData(HttpStatusCode.OK, "{}", ConsoleWriteOutcome.UnverifiedState, ConsoleWriteOutcome.UnverifiedDetail)]
    [InlineData(HttpStatusCode.GatewayTimeout, "", ConsoleWriteOutcome.UnverifiedState, ConsoleWriteOutcome.UnverifiedDetail)]
    public void AnUploadShowsWhatTheServerAnswered(HttpStatusCode status, string answer, params string[] shown)
    {
        using var context = Context(request => Task.FromResult(request.Method == HttpMethod.Get ? Json(OneScene) : ScriptedHttpHandler.Response(status, answer)));
        var page = RenderWithFile(context);

        page.Find("[data-pointcloud-ingest-button]").Click();

        var error = page.WaitForElement("[data-pointcloud-ingest-error]");
        Assert.Equal(shown, error.QuerySelectorAll("p").Select(line => line.TextContent));
    }

    [Fact]
    public void ALostAnswerToAnUploadIsNotShownAsNotSent()
    {
        using var context = Context(request => request.Method == HttpMethod.Get
            ? Task.FromResult(Json(OneScene))
            : throw new HttpRequestException("The connection was closed."));
        var page = RenderWithFile(context);

        page.Find("[data-pointcloud-ingest-button]").Click();

        Assert.Contains(ConsoleWriteOutcome.UnverifiedState, page.WaitForElement("[data-pointcloud-ingest-error]").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void ScenesAlreadyReadStayWhenTheyCannotBeReadAgain()
    {
        var reads = 0;
        using var context = Context(request => Task.FromResult(request.Method == HttpMethod.Post
            ? Json(Created)
            : reads++ == 0 ? Json(OneScene) : ScriptedHttpHandler.Response(HttpStatusCode.InternalServerError, "{}")));
        var page = RenderWithFile(context);

        page.Find("[data-pointcloud-ingest-button]").Click();

        Assert.NotNull(page.WaitForElement("[data-scenes-reread-failed]"));
        Assert.NotNull(page.Find("[data-scene-id=harbour]"));
        Assert.NotNull(page.Find("[data-pointcloud-ingest-success]"));
    }

    [Fact]
    public void AnUploadThatWasNotSentIsNotCalledUnconfirmed()
    {
        using var context = Context(request =>
        {
            if (request.Method == HttpMethod.Get) return Task.FromResult(Json(OneScene));
            request.Options.Set(ConsoleWriteOutcome.NotSent, true);
            throw new HttpRequestException("Sign in again.");
        });
        var page = RenderWithFile(context);

        page.Find("[data-pointcloud-ingest-button]").Click();

        var error = page.WaitForElement("[data-pointcloud-ingest-error]").TextContent;
        Assert.Contains("The request was not sent. Sign in again.", error, StringComparison.Ordinal);
        Assert.DoesNotContain(ConsoleWriteOutcome.UnverifiedState, error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFileTheBrowserCannotReadIsNotSent()
    {
        var uploads = 0;
        using var context = Context(request =>
        {
            if (request.Method == HttpMethod.Post) uploads++;
            return Task.FromResult(Json(request.Method == HttpMethod.Get ? OneScene : Created));
        });
        var page = RenderWithFile(context);
        await page.InvokeAsync(() => page.FindComponent<InputFile>().Instance.OnChange.InvokeAsync(new([new UnreadableFile()])));

        page.Find("[data-pointcloud-ingest-button]").Click();

        Assert.Contains("The selected file could not be read for upload.", page.WaitForElement("[data-pointcloud-ingest-error]").TextContent, StringComparison.Ordinal);
        Assert.Equal(0, uploads);
    }

    [Fact]
    public void AnUploadAnswerThatBreaksOffIsNotConfirmed()
    {
        using var context = Context(request => Task.FromResult(request.Method == HttpMethod.Get ? Json(OneScene) : BrokenAnswer()));
        var page = RenderWithFile(context);

        page.Find("[data-pointcloud-ingest-button]").Click();

        Assert.Contains(ConsoleWriteOutcome.UnverifiedState, page.WaitForElement("[data-pointcloud-ingest-error]").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void AListThatBreaksOffAfterAnUploadKeepsTheSuccessAndTheEarlierList()
    {
        var reads = 0;
        using var context = Context(request => Task.FromResult(request.Method == HttpMethod.Post
            ? Json(Created)
            : reads++ == 0 ? Json(OneScene) : BrokenAnswer()));
        var page = RenderWithFile(context);

        page.Find("[data-pointcloud-ingest-button]").Click();

        Assert.NotNull(page.WaitForElement("[data-scenes-reread-failed]"));
        Assert.NotNull(page.Find("[data-scene-id=harbour]"));
        Assert.NotNull(page.Find("[data-pointcloud-ingest-success]"));
    }

    [Fact]
    public void AnAnswerWithoutScenesIsNotShownAsEmpty()
    {
        using var context = Context(_ => Task.FromResult(Json("{}")));

        var page = context.Render<OperateScenesPage>();

        page.WaitForAssertion(() => Assert.Contains("unreadable response", page.Markup, StringComparison.Ordinal));
        Assert.DoesNotContain("No scenes listed", page.Markup, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("no library", "The 3D viewer library could not be loaded, so this scene cannot be shown here.")]
    [InlineData("no scene", "The scene could not be loaded.")]
    [InlineData("shown", null)]
    public void TheViewerSaysWhyNoSceneIsShown(string outcome, string? message)
    {
        using var context = new BunitContext();
        var module = context.JSInterop.SetupModule("./_content/Honua.Console.Shell/scene-viewer.js");
        module.Setup<bool>("init", _ => true).SetResult(outcome == "shown");
        module.Setup<bool>("hasViewerLibrary").SetResult(outcome != "no library");
        module.Setup<SceneViewer.SceneViewerErrorInfo?>("getLastError", _ => true).SetResult(null);
        module.SetupVoid("dispose", _ => true).SetVoidResult();

        var viewer = context.Render<SceneViewer>(parameters => parameters.Add(v => v.TilesetUrl, "https://server.example/scenes/a/tileset.json"));

        Assert.Equal(message, viewer.FindAll("[data-scene-viewer-message]").SingleOrDefault()?.TextContent);
        Assert.Empty(viewer.FindAll("circle"));
    }

    [Fact]
    public void TheViewerShowsSanitizedHttpErrorDetailWhenReported()
    {
        using var context = new BunitContext();
        var module = context.JSInterop.SetupModule("./_content/Honua.Console.Shell/scene-viewer.js");
        module.Setup<bool>("init", _ => true).SetResult(false);
        module.Setup<bool>("hasViewerLibrary").SetResult(true);
        module.Setup<SceneViewer.SceneViewerErrorInfo?>("getLastError", _ => true)
            .SetResult(new SceneViewer.SceneViewerErrorInfo(
                "http",
                403,
                "Access denied (HTTP 403). Check that you are signed in and permitted to view this scene."));
        module.SetupVoid("dispose", _ => true).SetVoidResult();

        var viewer = context.Render<SceneViewer>(parameters => parameters.Add(v => v.TilesetUrl, "https://server.example/scenes/a/tileset.json"));

        Assert.Equal(
            "Access denied (HTTP 403). Check that you are signed in and permitted to view this scene.",
            viewer.Find("[data-scene-viewer-message]").TextContent);
        Assert.Equal("403", viewer.Find("[data-scene-viewer]").GetAttribute("data-scene-viewer-error-status"));
    }

    [Fact]
    public async Task ALateAnswerForAnotherSceneIsDropped()
    {
        using var context = new BunitContext();
        var module = context.JSInterop.SetupModule("./_content/Honua.Console.Shell/scene-viewer.js");
        var first = module.Setup<bool>("init", call => (string?)call.Arguments[1] == "first");
        module.Setup<bool>("init", call => (string?)call.Arguments[1] == "second").SetResult(true);
        module.Setup<bool>("hasViewerLibrary").SetResult(true);
        module.SetupVoid("dispose", _ => true).SetVoidResult();
        var viewer = context.Render<SceneViewer>(parameters => parameters.Add(v => v.TilesetUrl, "first"));
        Assert.Equal("Loading the scene…", viewer.Find("[data-scene-viewer-message]").TextContent);
        viewer.Render(parameters => parameters.Add(v => v.TilesetUrl, "second"));

        await viewer.InvokeAsync(() => first.SetResult(false));

        Assert.Empty(viewer.FindAll("[data-scene-viewer-message]"));
    }

    [Fact]
    public void ASceneIsRemovedWhenNoneIsSelectedAndLoadedWhenItIsSelectedAgain()
    {
        using var context = new BunitContext();
        var module = context.JSInterop.SetupModule("./_content/Honua.Console.Shell/scene-viewer.js");
        module.Setup<bool>("init", _ => true).SetResult(true);
        module.SetupVoid("dispose", _ => true).SetVoidResult();
        var viewer = context.Render<SceneViewer>(parameters => parameters.Add(v => v.TilesetUrl, "first"));

        viewer.Render(parameters => parameters.Add(v => v.TilesetUrl, null));

        Assert.Equal("No scene is loaded.", viewer.Find("[data-scene-viewer-message]").TextContent);
        module.VerifyInvoke("dispose");

        viewer.Render(parameters => parameters.Add(v => v.TilesetUrl, "first"));

        Assert.Empty(viewer.FindAll("[data-scene-viewer-message]"));
        module.VerifyInvoke("init", 2);
    }

    [Fact]
    public async Task AnEarlierLoadOfTheSameSceneDoesNotReplaceTheLaterOne()
    {
        using var context = new BunitContext();
        var module = context.JSInterop.SetupModule("./_content/Honua.Console.Shell/scene-viewer.js");
        var earlier = module.Setup<bool>("init", _ => true);
        module.Setup<bool>("hasViewerLibrary").SetResult(true);
        module.SetupVoid("dispose", _ => true).SetVoidResult();
        var viewer = context.Render<SceneViewer>(parameters => parameters.Add(v => v.TilesetUrl, "first"));
        module.Setup<bool>("init", _ => true).SetResult(true);
        viewer.Render(parameters => parameters.Add(v => v.TilesetUrl, "second"));
        viewer.Render(parameters => parameters.Add(v => v.TilesetUrl, "first"));

        await viewer.InvokeAsync(() => earlier.SetResult(false));

        Assert.Empty(viewer.FindAll("[data-scene-viewer-message]"));
        Assert.Equal("true", viewer.Find("[data-scene-viewer]").GetAttribute("data-scene-bound"));
    }

    [Fact]
    public async Task ASceneThatIsNoLongerSelectedWhenTheViewerArrivesIsNotLoaded()
    {
        using var context = new BunitContext();
        var module = new LateViewerModule();
        context.Services.AddSingleton<IJSRuntime>(module);
        var viewer = context.Render<SceneViewer>(parameters => parameters.Add(v => v.TilesetUrl, "first"));
        viewer.Render(parameters => parameters.Add(v => v.TilesetUrl, null));

        await viewer.InvokeAsync(module.Arrival.SetResult);

        Assert.Equal(["import"], module.Calls);
        Assert.Equal("No scene is loaded.", viewer.Find("[data-scene-viewer-message]").TextContent);
    }

    private sealed class LateViewerModule : IJSRuntime, IJSObjectReference
    {
        public TaskCompletionSource Arrival { get; } = new();

        public List<string> Calls { get; } = [];

        public async ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
        {
            Calls.Add(identifier);
            if (identifier != "import") return default!;
            await Arrival.Task;
            return (TValue)(object)this;
        }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
            throw new NotSupportedException();

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class UnreadableFile : IBrowserFile
    {
        public string Name => "survey.las";

        public DateTimeOffset LastModified => default;

        public long Size => 10;

        public string ContentType => string.Empty;

        public Stream OpenReadStream(long maxAllowedSize, CancellationToken cancellationToken) =>
            StreamThatFailsWith(new JSException("The file could not be read."));
    }

    private static Stream StreamThatFailsWith(Exception failure)
    {
        var pipe = new Pipe();
        pipe.Writer.Complete(failure);
        return pipe.Reader.AsStream();
    }

    private static HttpResponseMessage BrokenAnswer() =>
        new(HttpStatusCode.OK) { Content = new StreamContent(StreamThatFailsWith(new IOException("The connection was closed."))) };

    private static string FormValue(string body, string name)
    {
        var field = body[(body.IndexOf($"name={name}", StringComparison.Ordinal) + 1)..];
        return field[(field.IndexOf("\r\n\r\n", StringComparison.Ordinal) + 4)..].Split("\r\n")[0];
    }

    private static HttpResponseMessage Json(string body) => ScriptedHttpHandler.Response(HttpStatusCode.OK, body);

    private static IRenderedComponent<OperateScenesPage> RenderWithFile(BunitContext context)
    {
        var page = context.Render<OperateScenesPage>();
        page.WaitForElement("[data-scene-id=harbour]");
        page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText("LAS sample", "survey.las"));
        return page;
    }

    private static BunitContext Context(Func<HttpRequestMessage, Task<HttpResponseMessage>> answer)
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        _ = new NumberCheckInterop(context);
        context.Services.AddSingleton<ConsoleAgentContextRegistry>();
        context.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        context.Services.AddSingleton<IConsoleCapabilityManifest>(
            new ConsoleCapabilityManifest([ConsoleCapabilityKeys.SceneCatalog, ConsoleCapabilityKeys.ScenePointCloudIngest]));
        context.Services.AddSingleton<IConsoleSceneClient>(new HttpConsoleSceneClient(
            new HttpClient(new DelegateHttpHandler((request, _) => answer(request))),
            LiveServerProfiles.Create(),
            new InMemoryConsoleAccountSessionStore()));
        return context;
    }
}
