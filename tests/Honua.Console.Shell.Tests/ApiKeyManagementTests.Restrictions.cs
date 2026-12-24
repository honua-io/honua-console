using System.Net;
using Bunit;
using Honua.Console.Shell.Pages;

namespace Honua.Console.Shell.Tests;

public sealed partial class ApiKeyManagementTests
{
    [Fact]
    public void RestrictionStillInTheDialogFieldIsSaved()
    {
        using var fixture = new Fixture();
        fixture.Handler.HasKey = true;
        var page = fixture.Context.Render<OperateApiKeysPage>();
        page.Find("[data-apikey-restrictions]").Click();
        page.Find("[data-edit-ip-input]").Input("203.0.113.0/24");

        page.Find("[data-edit-restrictions-save]").Click();

        page.WaitForAssertion(() => Assert.Equal(1, fixture.Handler.Mutations));
        Assert.Equal(["203.0.113.0/24"], fixture.Handler.Sent("allowedIpRanges"));
    }

    [Fact]
    public void RestrictionsChangedMeanwhileAreShownAndNotReplaced()
    {
        using var fixture = new Fixture();
        fixture.Handler.HasKey = true;
        var page = fixture.Context.Render<OperateApiKeysPage>();
        page.Find("[data-apikey-restrictions]").Click();
        page.Find("[data-edit-ip-input]").Input("203.0.113.0/24");
        fixture.Handler.StoredIpRanges = ["198.51.100.0/24"];

        page.Find("[data-edit-restrictions-save]").Click();

        Assert.Equal(0, fixture.Handler.Mutations);
        Assert.Contains("198.51.100.0/24", page.Find("[data-edit-restrictions-issue]").TextContent);
        Assert.Contains("203.0.113.0/24", page.Find("[data-edit-ip-pill]").TextContent);

        page.Find("[aria-label='Close restrictions editor']").Click();
        page.Find("[data-apikey-restrictions]").Click();
        page.Find("[data-edit-ip-input]").Input("203.0.113.0/24");
        page.Find("[data-edit-restrictions-save]").Click();

        page.WaitForAssertion(() => Assert.Equal(1, fixture.Handler.Mutations));
        Assert.Equal(["198.51.100.0/24", "203.0.113.0/24"], fixture.Handler.Sent("allowedIpRanges"));
    }

    [Theory]
    [InlineData("list unreadable", "could not be read")]
    [InlineData("key gone", "no longer in the list")]
    public void RestrictionsAreNotSavedWithoutTheCurrentOnes(string cause, string explanation)
    {
        using var fixture = new Fixture();
        fixture.Handler.HasKey = true;
        var page = fixture.Context.Render<OperateApiKeysPage>();
        page.Find("[data-apikey-restrictions]").Click();
        page.Find("[data-edit-ip-input]").Input("203.0.113.0/24");
        fixture.Handler.HasKey = cause != "key gone";
        fixture.Handler.Status = cause == "list unreadable" ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK;

        page.Find("[data-edit-restrictions-save]").Click();

        Assert.Equal(0, fixture.Handler.Mutations);
        Assert.Contains(explanation, page.Find("[data-edit-restrictions-issue]").TextContent);
    }

    [Theory]
    [InlineData("stored when opened")]
    [InlineData("stored later")]
    public void AKeyWithASettingConsoleDoesNotKnowIsNotSaved(string setting)
    {
        using var fixture = new Fixture();
        fixture.Handler.HasKey = true;
        fixture.Handler.HasUnknownRestriction = setting == "stored when opened";
        var page = fixture.Context.Render<OperateApiKeysPage>();
        page.Find("[data-apikey-restrictions]").Click();
        fixture.Handler.HasUnknownRestriction = true;
        page.Find("[data-edit-ip-input]").Input("203.0.113.0/24");

        page.Find("[data-edit-restrictions-save]").Click();

        Assert.Equal(0, fixture.Handler.Mutations);
        Assert.Contains("does not know: allowedRegions.", page.Find("[data-edit-restrictions-issue]").TextContent);
        Assert.Contains("203.0.113.0/24", page.Find("[data-edit-ip-pill]").TextContent);
    }

    [Fact]
    public void RefusedRestrictionsAreExplainedInTheOpenDialog()
    {
        using var fixture = new Fixture();
        fixture.Handler.HasKey = true;
        var page = fixture.Context.Render<OperateApiKeysPage>();
        fixture.Handler.WriteStatus = HttpStatusCode.BadRequest;
        page.Find("[data-apikey-restrictions]").Click();
        page.Find("[data-edit-ip-input]").Input("not-a-range");

        page.Find("[data-edit-restrictions-save]").Click();

        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("[data-apikey-restrictions-modal] [role=alert]")));
        Assert.Contains("not-a-range", page.Find("[data-edit-ip-pill]").TextContent);
    }
}
