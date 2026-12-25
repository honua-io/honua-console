using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

namespace Honua.Console.IntegrationTests.EditorRoundTrips;

public sealed class LivePageTests
{
    [Fact]
    public async Task ThePageIsNotDrawnAgain_WhileAControlIsUsed()
    {
        using var context = new BunitContext();
        var page = context.Render<CountedDrawings>();
        var redraw = Task.CompletedTask;
        var drawingsDuringUse = 0;

        page.Use("p", _ =>
        {
            redraw = Task.Run(() => page.InvokeAsync(page.Instance.Redraw));
            redraw.Wait(TimeSpan.FromMilliseconds(500));
            drawingsDuringUse = page.RenderCount;
        });
        await redraw;

        Assert.Equal(1, drawingsDuringUse);
        Assert.Equal(2, page.RenderCount);
    }

    private sealed class CountedDrawings : ComponentBase
    {
        public void Redraw() => StateHasChanged();

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenElement(0, "p");
            builder.CloseElement();
        }
    }
}
