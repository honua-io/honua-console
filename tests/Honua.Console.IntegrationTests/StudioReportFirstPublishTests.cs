using Bunit;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;

namespace Honua.Console.IntegrationTests;

public sealed class StudioReportFirstPublishTests
{
    private const string Notice = "[data-report-publish-unconfirmed]";
    private const string Title = "City parks";

    public static TheoryData<string> LostAnswers() => new(PublicationChangeAnswers.Lost);

    [Theory]
    [MemberData(nameof(LostAnswers))]
    public void ALostAnswer_IsNotConfirmedAndTheReportStays(string kind)
    {
        using var view = NewReport(new() { ChangeAnswer = () => PublicationChangeAnswers.Lose(kind) });

        view.Change("Publish…");

        var notice = view.Page.Find(Notice).TextContent;
        Assert.Contains("Not confirmed", notice, StringComparison.Ordinal);
        Assert.Contains("No such report was listed", notice, StringComparison.Ordinal);
        PublicationChangeAnswers.AssertDoesNotInviteARepeat(notice);
        Assert.Equal(Title, view.Page.Find("input[aria-label='Report title']").GetAttribute("value"));
        Assert.True(view.IsDirty);
    }

    [Fact]
    public void ALostAnswerToAStoredPublish_OffersThePublishedReport()
    {
        using var view = NewReport(new() { ChangeAnswer = () => PublicationChangeAnswers.Lose("504") });
        view.Server.Listed.AddRange(["Roads", Title, Title, "Buildings"]);

        view.Change("Publish…");
        Assert.Contains($"'{Title}' is published at 'listed-2'", view.Page.Find(Notice).TextContent, StringComparison.Ordinal);

        view.Confirm("Open the published report");

        view.Page.WaitForElement("[data-report-publication='pub-listed-2']");
        Assert.Empty(view.Page.FindAll(Notice));
    }

    [Fact]
    public void AReportWithItsOwnAddress_IsFoundByThatAddress()
    {
        using var view = NewReport(new() { ChangeAnswer = () => PublicationChangeAnswers.Lose("504") }, "listed-0");
        view.Server.Listed.AddRange(["Roads", Title]);

        view.Change("Publish…");

        Assert.Contains("'Roads' is published at 'listed-0'", view.Page.Find(Notice).TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void WhileTheListCannotBeRead_TheReportIsNotPublishedAgain()
    {
        using var view = NewReport(new() { ChangeAnswer = () => PublicationChangeAnswers.Lose("timeout"), ReadsFailAfterAChange = true });
        view.Change("Publish…");
        Assert.True(view.Button("Publish…").HasAttribute("disabled"));

        view.Server.ReadsFail = false;
        view.Click("Look again");

        Assert.False(view.Button("Publish…").HasAttribute("disabled"));
        Assert.Single(view.Server.Changes);
    }

    [Fact]
    public void ALaterRefusal_KeepsTheNotice()
    {
        using var view = NewReport(new() { ChangeAnswer = () => PublicationChangeAnswers.Lose("504") });
        view.Change("Publish…");
        view.Server.ChangeAnswer = PublicationChangeAnswers.RefuseForAMissingLayer;

        view.Change("Publish…");

        Assert.Contains("HTTP 504", view.Page.Find(Notice).TextContent, StringComparison.Ordinal);
        Assert.Contains(PublicationChangeAnswers.MissingLayer, view.Page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void ALaterPublishThatIsConfirmed_RemovesTheNotice()
    {
        using var view = NewReport(new() { ChangeAnswer = () => PublicationChangeAnswers.Lose("504") });
        view.Change("Publish…");
        view.Server.ChangeAnswer = null;

        view.Change("Publish…");

        Assert.Empty(view.Page.FindAll(Notice));
    }

    [Theory]
    [InlineData("confirmed", ConsoleNotificationLevel.Success, "was made")]
    [InlineData("504", ConsoleNotificationLevel.Warning, "may be live")]
    [InlineData("refused", ConsoleNotificationLevel.Error, PublicationChangeAnswers.MissingLayer)]
    public async Task AnAnswerAfterTheReportWasLeft_IsStillAnnounced(string answer, ConsoleNotificationLevel level, string text)
    {
        var gate = new TaskCompletionSource();
        using var view = new ReportEditor(new()
        {
            ChangeGate = gate.Task,
            ChangeAnswer = answer switch
            {
                "confirmed" => null,
                "refused" => PublicationChangeAnswers.RefuseForAMissingLayer,
                _ => () => PublicationChangeAnswers.Lose(answer)
            }
        });
        view.Button("Roll back to r1").Click();
        view.Page.WaitForAssertion(() => Assert.Single(view.Server.Changes));
        await view.Page.InvokeAsync(() => view.Navigation.NavigateTo(view.Navigation.GetUriWithQueryParameter("publicationId", "pub-other")));
        view.Page.WaitForElement("[data-report-publication='pub-other']");

        gate.SetResult();

        view.Page.WaitForAssertion(() =>
        {
            var notification = Assert.Single(view.Notifications);
            Assert.Equal(level, notification.Level);
            Assert.Contains(text, notification.Message, StringComparison.Ordinal);
            Assert.Contains("Public works overview", notification.Message, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void AConfirmedRollback_IsNotSentWhileAnEarlierChangeIsOpen()
    {
        using var view = new ReportEditor(new() { ChangeAnswer = () => PublicationChangeAnswers.Lose("504"), ReadsFailAfterAChange = true });
        view.Click("Edit / republish");
        view.Page.Find("input[aria-label='Report title']").Input("Mine");
        view.Click("Roll back to r1");
        view.Click("Republish…");
        Assert.Single(view.Server.Changes);

        view.Page.Find("[data-console-confirm-accept]").Click();

        Assert.Single(view.Server.Changes);
    }

    private static ReportEditor NewReport(FakePublicationServer server, string address = "")
    {
        var view = new ReportEditor(server);
        view.Click("New report");
        view.Page.Find("input[aria-label='Report title']").Input(Title);
        view.Page.Find("input[placeholder='monthly-infrastructure']").Change(address);
        view.Click("Add binding");
        view.Page.Find("[data-report-bindings] input[placeholder='incidents']").Change("parks");
        view.Page.Find("[data-report-bindings] input[placeholder^='content']").Change("content:parks");
        view.Click("+ Panel");
        view.Page.Find("[data-report-inspector] input[placeholder='incidents']").Change("parks");
        return view;
    }
}
