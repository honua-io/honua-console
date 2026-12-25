using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed class PublishingChangeOutcomeTests
{
    private const string TitleInput = "input[aria-label='Republish title']";
    private const string Notice = "[data-publication-unconfirmed]";

    public static TheoryData<string, string> LostAnswers()
    {
        var cases = new TheoryData<string, string>();
        foreach (var kind in PublicationChangeAnswers.Lost)
        {
            cases.Add("Republish", kind);
            cases.Add("Roll back to rev 1", kind);
        }

        return cases;
    }

    [Theory]
    [InlineData("Republish")]
    [InlineData("Roll back to rev 1")]
    public void ARefusedChange_ShowsTheServersReasonAndKeepsThePublicationAndTitle(string action)
    {
        using var view = new PublishingView(new() { ChangeAnswer = PublicationChangeAnswers.RefuseForAMissingLayer });

        view.Change(action);

        Assert.Contains(PublicationChangeAnswers.MissingLayer, view.Page.Find("[data-publication-lookup]").TextContent, StringComparison.Ordinal);
        Assert.DoesNotContain("changed since", view.Page.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("reload before retrying", view.Page.Markup, StringComparison.Ordinal);
        Assert.Contains("/published/public-works", view.Page.Markup, StringComparison.Ordinal);
        Assert.Equal("Typed title", view.Page.Find(TitleInput).GetAttribute("value"));
        Assert.Contains(PublicationChangeAnswers.MissingLayer, view.Announcement, StringComparison.Ordinal);
    }

    [Fact]
    public void ARepublishRefusedBecauseThePublicationChanged_SaysSo()
    {
        using var view = new PublishingView(new() { ChangesElsewhereBeforeAChange = true });

        view.Change("Republish");

        Assert.Contains("This publication changed since you opened it", view.Announcement, StringComparison.Ordinal);
        Assert.DoesNotContain("someone else", view.Page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void ARefusedRepublishWhoseCauseCannotBeChecked_SaysNeitherChangedNorUnchanged()
    {
        using var view = new PublishingView(new() { ChangeAnswer = PublicationChangeAnswers.RefuseForAMissingLayer, ReadsFailAfterAChange = true });

        view.Change("Republish");

        Assert.Contains(PublicationChangeAnswers.MissingLayer, view.Announcement, StringComparison.Ordinal);
        Assert.Contains("could not check whether the publication changed", view.Announcement, StringComparison.Ordinal);
        Assert.DoesNotContain("so nothing was changed", view.Announcement, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(LostAnswers))]
    public void ALostAnswer_IsNotConfirmedAndThePublicationIsReadAgain(string action, string kind)
    {
        using var view = new PublishingView(new() { ChangeAnswer = () => PublicationChangeAnswers.Lose(kind) });

        view.Change(action);

        Assert.Contains("Not confirmed", view.Page.Find(Notice).TextContent, StringComparison.Ordinal);
        Assert.Contains("Revision 2 was live when this page last read the publication, the same as before", view.Page.Find(Notice).TextContent, StringComparison.Ordinal);
        Assert.StartsWith("Not confirmed", view.Announcement, StringComparison.Ordinal);
        PublicationChangeAnswers.AssertDoesNotInviteARepeat(view.Page.Find(Notice).TextContent + view.Announcement);
        Assert.DoesNotContain("Couldn't", view.Announcement, StringComparison.Ordinal);
        Assert.Single(view.Server.Changes);
        Assert.False(view.Button(action).HasAttribute("disabled"));
        Assert.Equal("Typed title", view.Page.Find(TitleInput).GetAttribute("value"));
    }

    [Fact]
    public void ALostAnswerToAStoredRepublish_ShowsTheRevisionThatIsLiveNow()
    {
        using var view = new PublishingView(new() { ChangeAnswer = () => PublicationChangeAnswers.Lose("504"), StoresTheChangeFirst = true });

        view.Change("Republish");

        Assert.Contains("Revision 3 was live when this page last read the publication. Before, it was revision 2.", view.Page.Find(Notice).TextContent, StringComparison.Ordinal);
        Assert.False(view.Button("Roll back to rev 2").HasAttribute("disabled"));
    }

    [Fact]
    public void AfterALostAnswer_NoChangeIsOfferedUntilThePublicationWasRead()
    {
        using var view = new PublishingView(new() { ChangeAnswer = () => PublicationChangeAnswers.Lose("timeout"), ReadsFailAfterAChange = true });

        view.Change("Republish");

        Assert.Contains("the change may be live", view.Page.Find(Notice).TextContent, StringComparison.Ordinal);
        Assert.True(view.Button("Republish").HasAttribute("disabled"));
        Assert.True(view.Button("Roll back to rev 1").HasAttribute("disabled"));

        view.Server.ReadsFail = false;
        view.Button("Read again").Click();

        view.Page.WaitForAssertion(() => Assert.False(view.Button("Republish").HasAttribute("disabled")));
        Assert.Contains("Revision 2 was live", view.Page.Find(Notice).TextContent, StringComparison.Ordinal);
        Assert.Single(view.Server.Changes);
    }

    [Fact]
    public void AnUnavailableServerWithAReason_ShowsThatReasonAsNotConfirmed()
    {
        using var view = new PublishingView(new() { ChangeAnswer = PublicationChangeAnswers.BeUnavailableWithAReason });

        view.Change("Republish");

        Assert.Contains($"Not confirmed. {PublicationChangeAnswers.Maintenance}.", view.Page.Find(Notice).TextContent, StringComparison.Ordinal);
        Assert.Contains(PublicationChangeAnswers.Maintenance, view.Announcement, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Republish")]
    [InlineData("Roll back to rev 1")]
    public void AChangeThatWasNotSent_IsReportedAsNotMade(string action)
    {
        using var view = new PublishingView(new() { ChangesAreNotSent = true });

        view.Change(action);

        Assert.Contains("The request was not sent. The Console session changed.", view.Announcement, StringComparison.Ordinal);
        Assert.StartsWith("Couldn't", view.Announcement, StringComparison.Ordinal);
        Assert.Empty(view.Page.FindAll(Notice));
    }

    [Fact]
    public void ALaterRefusal_KeepsTheEarlierChangeUnconfirmed()
    {
        using var view = new PublishingView(new() { ChangeAnswer = () => PublicationChangeAnswers.Lose("504") });
        view.Change("Republish");
        view.Server.ChangeAnswer = PublicationChangeAnswers.RefuseForAMissingLayer;

        view.ChangeAgain("Republish");

        Assert.Contains("HTTP 504", view.Page.Find(Notice).TextContent, StringComparison.Ordinal);
        Assert.Equal(2, view.Server.Changes.Count);
    }

    [Fact]
    public void ALaterChangeThatStopsAtItsFirstRead_KeepsTheEarlierChangeUnconfirmed()
    {
        using var view = new PublishingView(new() { ChangeAnswer = () => PublicationChangeAnswers.Lose("504") });
        view.Change("Republish");
        view.Server.ReadsFail = true;

        view.ChangeAgain("Republish");

        Assert.Contains("HTTP 504", view.Page.Find(Notice).TextContent, StringComparison.Ordinal);
        Assert.Single(view.Server.Changes);
    }

    [Fact]
    public void ALaterChangeThatIsConfirmed_RemovesTheNotice()
    {
        using var view = new PublishingView(new() { ChangeAnswer = () => PublicationChangeAnswers.Lose("504") });
        view.Change("Republish");
        view.Server.ChangeAnswer = null;

        view.ChangeAgain("Republish");

        view.Page.WaitForAssertion(() => Assert.Empty(view.Page.FindAll(Notice)));
    }

    private sealed class PublishingView : IDisposable
    {
        private readonly BunitContext _context = new();

        public PublishingView(FakePublicationServer server)
        {
            Server = server;
            _context.JSInterop.Mode = JSRuntimeMode.Loose;
            _context.AddConsoleNotifications();
            var baseUri = new Uri("https://honua.test");
            var client = new HonuaContentPublicationHttpClient(new HttpClient(server) { BaseAddress = baseUri }, new(baseUri));
            _context.Services.AddSingleton<IPublishingWorkspaceDataSource>(
                new HonuaServerPublishingWorkspaceDataSource(client, new([FakePublicationServer.PublicationId])));
            _context.Services.AddSingleton<IServiceLayerPublishOperation>(new UnsupportedServiceLayerPublishOperation());
            _context.Services.AddSingleton<IOperateTransitionDataSource>(new UnsupportedOperateTransitionDataSource());
            _context.Services.GetRequiredService<NavigationManager>()
                .NavigateTo($"/operate/publishing?publicationId={FakePublicationServer.PublicationId}");
            Page = _context.Render<OperatePublishingPage>();
            Page.WaitForElement(TitleInput).Input("Typed title");
        }

        public FakePublicationServer Server { get; }

        public IRenderedComponent<OperatePublishingPage> Page { get; }

        public string Announcement => Assert.Single(Notifications).Message;

        private IReadOnlyList<ConsoleNotification> Notifications =>
            _context.Services.GetRequiredService<IConsoleNotificationService>().Notifications;

        public AngleSharp.Dom.IElement Button(string text) =>
            Page.FindAll("[data-publication-lookup] button").Single(button => button.TextContent.Trim() == text);

        public void Change(string action) => Change(action, 1);

        public void ChangeAgain(string action) => Change(action, 2);

        private void Change(string action, int announcements)
        {
            Button(action).Click();
            Page.Find("[data-console-confirm-accept]").Click();
            Page.WaitForState(() => Notifications.Count == announcements && !Button("Review").HasAttribute("disabled"));
        }

        public void Dispose() => _context.Dispose();
    }
}
