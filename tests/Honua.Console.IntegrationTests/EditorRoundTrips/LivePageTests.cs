using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

namespace Honua.Console.IntegrationTests.EditorRoundTrips;

public sealed class LivePageTests
{
    [Fact]
    public async Task AnEventSentWhileThePageIsDrawing_ReachesTheNewDrawing()
    {
        using var context = new BunitContext();
        var page = context.Render<RedrawnButton>();
        var drawing = new TaskCompletionSource();
        using var pressed = new ManualResetEventSlim();
        var redraw = Task.Run(() => page.InvokeAsync(() =>
        {
            drawing.SetResult();
            pressed.Wait(LivePage.Patience);
            page.Instance.Redraw();
        }));
        await drawing.Task;

        var press = Task.Run(() => page.Press("button"));
        await Task.Delay(500);
        pressed.Set();
        await Task.WhenAll(redraw, press);

        page.WaitForAssertion(() => Assert.Equal(1, page.Instance.Presses));
    }

    private sealed class RedrawnButton : ComponentBase
    {
        private int _drawing;

        public int Presses { get; private set; }

        public void Redraw()
        {
            _drawing++;
            StateHasChanged();
        }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenElement(0, "button");
            builder.SetKey(_drawing);
            builder.AddAttribute(1, "onclick", EventCallback.Factory.Create(this, () => Presses++));
            builder.CloseElement();
        }
    }
}
