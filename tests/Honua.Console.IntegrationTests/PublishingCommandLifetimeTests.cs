using Bunit;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed partial class PublishingNavigationTests
{
    [Theory]
    [InlineData(ConsolePresentationMode.Legacy)]
    [InlineData(ConsolePresentationMode.V4)]
    public async Task EarlierRepublishDoesNotLockNewPublication(ConsolePresentationMode presentation)
    {
        using var context = CreateContext(presentation == ConsolePresentationMode.V4);
        var source = new PublishingSource();
        var earlierRepublish = new TaskCompletionSource<PublishingLookupResult>();
        var nextRepublish = new TaskCompletionSource<PublishingLookupResult>();
        source.PendingRepublishes.Add("second", earlierRepublish);
        source.PendingRepublishes.Add("third", nextRepublish);
        context.Services.AddSingleton<IPublishingWorkspaceDataSource>(source);
        var navigation = context.Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("/operate/publishing?publicationId=second");
        var page = context.Render<OperatePublishingPage>();
        page.FindAll("[data-publication-lookup] button.console-button")
            .Single(button => button.TextContent.Trim() == "Republish").Click();
        page.Find("[data-console-confirm-accept]").Click();
        Assert.Equal(new[] { "second" }, source.Writes);

        await page.InvokeAsync(() => navigation.NavigateTo("/operate/publishing?publicationId=third"));

        page.WaitForAssertion(() => Assert.Contains("Release third", page.Markup));
        Assert.False(page.Find("input[aria-label='Republish title']").HasAttribute("disabled"));
        page.FindAll("[data-publication-lookup] button.console-button")
            .Single(button => button.TextContent.Trim() == "Republish").Click();
        page.Find("[data-console-confirm-accept]").Click();
        Assert.Equal(new[] { "second", "third" }, source.Writes);

        await page.InvokeAsync(() => earlierRepublish.SetResult(Result("old-write")));
        Assert.Contains("Release third", page.Markup);
        Assert.DoesNotContain("Release old-write", page.Markup);
        Assert.True(page.Find("input[aria-label='Republish title']").HasAttribute("disabled"));

        await page.InvokeAsync(() => nextRepublish.SetResult(Result("third-updated")));
        page.WaitForAssertion(() => Assert.Contains("Release third-updated", page.Markup));
        Assert.False(page.Find("input[aria-label='Republish title']").HasAttribute("disabled"));
    }

    [Fact]
    public async Task AnUnconfirmedAnswer_DoesNotLockOrReadThePublicationOpenedAfterIt()
    {
        using var context = CreateContext(enabled: true);
        var source = new PublishingSource();
        var republish = new TaskCompletionSource<PublishingLookupResult>();
        source.PendingRepublishes.Add("second", republish);
        context.Services.AddSingleton<IPublishingWorkspaceDataSource>(source);
        var navigation = context.Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("/operate/publishing?publicationId=second");
        var page = context.Render<OperatePublishingPage>();
        page.FindAll("[data-publication-lookup] button.console-button")
            .Single(button => button.TextContent.Trim() == "Republish").Click();
        page.Find("[data-console-confirm-accept]").Click();
        await page.InvokeAsync(() => navigation.NavigateTo("/operate/publishing?publicationId=third"));
        page.WaitForAssertion(() => Assert.Contains("Release third", page.Markup));
        var lookups = source.Lookups.Count;

        var lost = PublishingLookupResult.FromCapabilityState(new("Publishing", "Unavailable", "POST", "Publication 'second': no answer."));
        await page.InvokeAsync(() => republish.SetResult(lost with { Unconfirmed = true }));

        Assert.Equal(lookups, source.Lookups.Count);
        Assert.Empty(page.FindAll("[data-publication-unconfirmed]"));
        Assert.Contains("Release third", page.Markup);
        Assert.False(page.Find("input[aria-label='Republish title']").HasAttribute("disabled"));
        var notification = Assert.Single(context.Services.GetRequiredService<IConsoleNotificationService>().Notifications);
        Assert.Contains("Publication 'second'", notification.Message);
    }
}
