using System.Net;
using Bunit;
using Honua.Console.Contracts;
using Microsoft.AspNetCore.Components;

namespace Honua.Console.IntegrationTests;

public sealed class StudioReportChangeOutcomeTests
{
    private const string TitleInput = "input[aria-label='Report title']";
    private const string Notice = "[data-publication-unconfirmed]";
    private const string AccessStaysOpen = "You can still change who can see it";
    private const string EditsBehind = "[data-report-edits-behind]";

    public static TheoryData<string> LostAnswers() => new(PublicationChangeAnswers.Lost);

    [Theory]
    [InlineData("Republish…")]
    [InlineData("Roll back to r1")]
    public void ARefusedChange_ShowsTheServersReasonAlone(string action)
    {
        using var view = Edited(new() { ChangeAnswer = PublicationChangeAnswers.RefuseForAMissingLayer });

        view.Change(action);

        Assert.Equal(PublicationChangeAnswers.MissingLayer, view.Page.Find("[role='status']").TextContent.Trim());
        Assert.Empty(view.Page.FindAll(EditsBehind));
        Assert.Equal("Mine", view.Page.Find(TitleInput).GetAttribute("value"));
    }

    [Fact]
    public void ARepublishRefusedBecauseThePublicationChanged_KeepsTheEditsAndSaysHowToGoOn()
    {
        using var view = Edited(new());
        view.Server.ChangeElsewhere();

        view.Change("Republish…");

        Assert.Contains("This publication changed since you opened it", view.Page.Find("[role='status']").TextContent, StringComparison.Ordinal);
        AssertEditsAreBehind(view);
    }

    [Theory]
    [MemberData(nameof(LostAnswers))]
    public void ALostAnswerToARepublish_IsNotConfirmedAndTheEditsStay(string kind)
    {
        using var view = Edited(new() { ChangeAnswer = () => PublicationChangeAnswers.Lose(kind) });

        view.Change("Republish…");

        Assert.Contains("Revision 2 was live when this page last read the publication, the same as before", view.Page.Find(Notice).TextContent, StringComparison.Ordinal);
        PublicationChangeAnswers.AssertDoesNotInviteARepeat(view.Page.Find(Notice).TextContent);
        Assert.Equal("Mine", view.Page.Find(TitleInput).GetAttribute("value"));
        Assert.True(view.IsDirty);
        Assert.False(view.Button("Republish…").HasAttribute("disabled"));
        Assert.Single(view.Server.Changes);
    }

    [Theory]
    [MemberData(nameof(LostAnswers))]
    public void ALostAnswerToARollback_IsNotConfirmed(string kind)
    {
        using var view = new ReportEditor(new() { ChangeAnswer = () => PublicationChangeAnswers.Lose(kind) });

        view.Click("Roll back to r1");

        Assert.Contains("Not confirmed", view.Page.Find(Notice).TextContent, StringComparison.Ordinal);
        PublicationChangeAnswers.AssertDoesNotInviteARepeat(view.Page.Find(Notice).TextContent);
        Assert.False(view.Button("Roll back to r1").HasAttribute("disabled"));
        Assert.Single(view.Server.Changes);
    }

    [Fact]
    public void ALostAnswerToAStoredRepublish_KeepsTheEditsAndSaysHowToGoOn()
    {
        using var view = Edited(new() { ChangeAnswer = () => PublicationChangeAnswers.Lose("504"), StoresTheChangeFirst = true });

        view.Change("Republish…");

        Assert.Contains("Revision 3 was live when this page last read the publication. Before, it was revision 2.", view.Page.Find(Notice).TextContent, StringComparison.Ordinal);
        AssertEditsAreBehind(view);
    }

    [Fact]
    public void AfterALostAnswer_NoChangeIsOfferedUntilThePublicationWasRead()
    {
        using var view = Edited(new() { ChangeAnswer = () => PublicationChangeAnswers.Lose("timeout"), ReadsFailAfterAChange = true });

        view.Change("Republish…");

        foreach (var action in new[] { "Republish…", "Update policy", "Roll back to r1", "Edit / republish" })
        {
            Assert.True(view.Button(action).HasAttribute("disabled"), action);
        }

        view.Server.ReadsFail = false;
        view.Click("Read again");

        Assert.False(view.Button("Republish…").HasAttribute("disabled"));
        Assert.Equal("Mine", view.Page.Find(TitleInput).GetAttribute("value"));
        Assert.Single(view.Server.Changes);
    }

    [Theory]
    [InlineData("Republish…")]
    [InlineData("Roll back to r1")]
    public void AChangeThatWasNotSent_IsReportedAsNotMade(string action)
    {
        using var view = Edited(new() { ChangesAreNotSent = true });

        view.Confirm(action);

        view.Page.WaitForAssertion(() =>
            Assert.Equal("The request was not sent. The Console session changed.", view.Page.Find("[role='status']").TextContent.Trim()));
        Assert.Empty(view.Page.FindAll(Notice));
        Assert.Equal("Mine", view.Page.Find(TitleInput).GetAttribute("value"));
    }

    [Fact]
    public void AfterALostRollback_AFailedTryAgainLeavesTheActionsOff()
    {
        using var view = new ReportEditor(new()
        {
            DocumentStatus = HttpStatusCode.Forbidden,
            ChangeAnswer = () => PublicationChangeAnswers.Lose("timeout"),
            ReadsFailAfterAChange = true
        });
        view.Click("Edit / republish");
        view.Change("Roll back to r1");
        Assert.DoesNotContain(AccessStaysOpen, view.Page.Markup, StringComparison.Ordinal);

        view.Click("Try again");

        Assert.Contains("the change may be live", view.Page.Find(Notice).TextContent, StringComparison.Ordinal);
        Assert.True(view.Button("Roll back to r1").HasAttribute("disabled"));
    }

    [Fact]
    public void ALaterRefusal_KeepsTheEarlierChangeUnconfirmed()
    {
        using var view = Edited(new() { ChangeAnswer = () => PublicationChangeAnswers.Lose("504") });
        view.Change("Republish…");
        view.Server.ChangeAnswer = PublicationChangeAnswers.RefuseForAMissingLayer;

        view.Change("Republish…");

        Assert.Contains("HTTP 504", view.Page.Find(Notice).TextContent, StringComparison.Ordinal);
        Assert.Equal(2, view.Server.Changes.Count);
    }

    [Fact]
    public void ALaterChangeThatStopsAtItsFirstRead_KeepsTheEarlierChangeUnconfirmed()
    {
        using var view = Edited(new() { ChangeAnswer = () => PublicationChangeAnswers.Lose("504") });
        view.Change("Republish…");
        view.Server.ReadsFail = true;

        view.Change("Republish…");

        Assert.Contains("HTTP 504", view.Page.Find(Notice).TextContent, StringComparison.Ordinal);
        Assert.Single(view.Server.Changes);
    }

    [Fact]
    public void ALaterRefusalBecauseThePublicationChanged_ShowsTheRevisionThatIsLiveNow()
    {
        using var view = Edited(new() { ChangeAnswer = () => PublicationChangeAnswers.Lose("504") });
        view.Change("Republish…");
        view.Server.ChangeAnswer = null;
        view.Server.StoreAnEarlierChange();

        view.Change("Republish…");

        Assert.Contains("Revision 3 was live", view.Page.Find(Notice).TextContent, StringComparison.Ordinal);
        AssertEditsAreBehind(view);
    }

    [Fact]
    public void ALaterChangeThatIsConfirmed_RemovesTheNotice()
    {
        using var view = Edited(new() { ChangeAnswer = () => PublicationChangeAnswers.Lose("504") });
        view.Change("Republish…");
        view.Server.ChangeAnswer = null;

        view.Change("Republish…");

        Assert.Empty(view.Page.FindAll(Notice));
    }

    [Fact]
    public void AnAccessChangeRefusedBecauseThePublicationChanged_SaysSoWithoutNamingEdits()
    {
        using var view = new ReportEditor(new() { DocumentStatus = HttpStatusCode.Forbidden });
        view.Click("Edit / republish");
        Assert.Contains(AccessStaysOpen, view.Page.Markup, StringComparison.Ordinal);
        view.Server.ChangeElsewhere();

        view.Change("Update policy");

        Assert.Contains("This publication changed since you opened it", view.Page.Find("[role='status']").TextContent, StringComparison.Ordinal);
        Assert.Contains("open the live version", view.Page.Find(EditsBehind).TextContent, StringComparison.Ordinal);
        Assert.DoesNotContain("Your edits are still here", view.Page.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain(AccessStaysOpen, view.Page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void ARefusedRepublishWhoseCauseCannotBeChecked_SaysNeitherChangedNorUnchanged()
    {
        using var view = Edited(new() { ChangeAnswer = PublicationChangeAnswers.RefuseForAMissingLayer, ReadsFailAfterAChange = true });

        view.Change("Republish…");

        var status = view.Page.Find("[role='status']").TextContent;
        Assert.StartsWith(PublicationChangeAnswers.MissingLayer, status.Trim(), StringComparison.Ordinal);
        Assert.Contains("could not check whether the publication changed", status, StringComparison.Ordinal);
        Assert.Empty(view.Page.FindAll(EditsBehind));
    }

    [Fact]
    public async Task ALateAnswer_DoesNotTouchThePublicationOpenedAfterIt()
    {
        var gate = new TaskCompletionSource();
        using var view = new ReportEditor(new() { ChangeAnswer = () => PublicationChangeAnswers.Lose("504"), ChangeGate = gate.Task });
        view.Button("Roll back to r1").Click();
        view.Page.WaitForAssertion(() => Assert.Single(view.Server.Changes));

        await view.Page.InvokeAsync(() => view.Navigation.NavigateTo(view.Navigation.GetUriWithQueryParameter("publicationId", "pub-other")));
        view.Page.WaitForElement("[data-report-publication='pub-other']");
        var renders = view.Page.RenderCount;
        gate.SetResult();

        view.Page.WaitForState(() => view.Page.RenderCount > renders);
        Assert.False(view.Button("Roll back to r1").HasAttribute("disabled"));
        Assert.Empty(view.Page.FindAll(Notice));
        Assert.NotEmpty(view.Page.FindAll("[data-report-publication='pub-other']"));
    }

    private static ReportEditor Edited(FakePublicationServer server)
    {
        var view = new ReportEditor(server);
        view.Click("Edit / republish");
        view.Page.Find(TitleInput).Input("Mine");
        return view;
    }

    private static void AssertEditsAreBehind(ReportEditor view)
    {
        Assert.Contains("drops these edits", view.Page.Find(EditsBehind).TextContent, StringComparison.Ordinal);
        Assert.Equal("Mine", view.Page.Find(TitleInput).GetAttribute("value"));
        Assert.True(view.IsDirty);
        Assert.True(view.Button("Republish…").HasAttribute("disabled"));
        Assert.False(view.Button("Edit / republish").HasAttribute("disabled"));
    }
}
