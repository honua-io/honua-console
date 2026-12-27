using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Honua.Sdk.Admin.Models;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed partial class PublishWizardWorkspaceRenderTests
{
    [Fact]
    public async Task Wizard_PublishesInTheLinkedFolderWithoutAnotherConfirmation()
    {
        var publish = new RecordingPublishOperation();
        using var ctx = FolderContext(publish, new PublishingAuthority());
        var cut = ctx.Render<PublishWizardWorkspace>(parameters => parameters.Add(wizard => wizard.InitialFolderId, "transport"));
        cut.Find("[data-new-service-name]").Input("roads");
        await ContinueAsync(cut);

        await PublishStreamsAsync(cut);

        Assert.Equal(new OptionalString("transport"), Assert.Single(publish.Commands).FolderId);
    }

    [Fact]
    public async Task Wizard_DoesNotPublishInTheLinkedFolderAfterTheEnvironmentChanged()
    {
        var publish = new RecordingPublishOperation();
        var authority = new PublishingAuthority();
        using var ctx = FolderContext(publish, authority);
        var cut = ctx.Render<PublishWizardWorkspace>(parameters => parameters.Add(wizard => wizard.InitialFolderId, "transport"));
        cut.Find("[data-new-service-name]").Input("roads");
        await ContinueAsync(cut);
        authority.Binding = "another-environment";

        await PublishStreamsAsync(cut);

        Assert.Empty(publish.Commands);
        Assert.Contains("environment changed", cut.Find("[data-publish-result]").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Wizard_DoesNotConfirmALinkedFolderThatIsNotListed()
    {
        using var ctx = FolderContext(new RecordingPublishOperation(), new PublishingAuthority());

        var cut = ctx.Render<PublishWizardWorkspace>(parameters => parameters.Add(wizard => wizard.InitialFolderId, "removed"));

        Assert.True(cut.Find("[data-publish-folder-review]").HasAttribute("disabled"));
        Assert.Contains("Selected Folder unavailable", cut.Find("[data-publish-folder]").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Wizard_ReviewNamesTheFolderAndThePublicName()
    {
        using var ctx = FolderContext(new RecordingPublishOperation(), new PublishingAuthority());
        var cut = ctx.Render<PublishWizardWorkspace>(parameters => parameters.Add(wizard => wizard.InitialFolderId, "transport"));
        cut.Find("[data-new-service-name]").Input("roads");
        cut.Find("[data-service-public-name]").Change("city-roads");
        await ContinueAsync(cut);
        cut.Find("[data-connection-picker]").Change("conn-a");
        cut.Find("[data-table-picker]").Change("hydro.streams");
        await ContinueAsync(cut);

        Assert.Equal("Transport", cut.Find("[data-review-folder]").TextContent);
        Assert.Equal("city-roads", cut.Find("[data-review-public-name]").TextContent);
    }

    [Fact]
    public async Task Wizard_AnotherTableIsNotShownAsPublished()
    {
        using var ctx = NewContext(StubOperateData.WithFixtures(), new RecordingPublishOperation());
        var cut = ctx.Render<PublishWizardWorkspace>();
        await SelectServiceAndAdvanceAsync(cut);
        await PublishStreamsAsync(cut);
        Assert.DoesNotContain("<dt>URL</dt><dd>assigned on publish</dd>", cut.Markup, StringComparison.Ordinal);

        await ShowStepAsync(cut, 1);
        cut.Find("[data-table-picker]").Change("hydro.basins");
        await ShowStepAsync(cut, 2);

        Assert.Contains("<dt>URL</dt><dd>assigned on publish</dd>", cut.Markup, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, "basins")]
    [InlineData("Rivers", "Rivers")]
    public async Task Wizard_TheSuggestedLayerNameFollowsTheTable(string? typed, string expected)
    {
        using var ctx = NewContext(StubOperateData.WithFixtures(), new RecordingPublishOperation());
        var cut = ctx.Render<PublishWizardWorkspace>();
        await SelectServiceAndAdvanceAsync(cut);
        cut.Find("[data-connection-picker]").Change("conn-a");
        cut.Find("[data-table-picker]").Change("hydro.streams");
        if (typed is not null) cut.Find("[data-layer-name]").Input(typed);

        cut.Find("[data-table-picker]").Change("hydro.basins");

        Assert.Equal(expected, cut.Find("[data-layer-name]").GetAttribute("value"));
    }

    [Theory]
    [InlineData(null, "basins")]
    [InlineData("Rivers", "Rivers")]
    public void QuickPublish_TheSuggestedNamesFollowTheTable(string? typed, string expected)
    {
        using var ctx = NewContext(StubOperateData.WithFixtures(), new RecordingPublishOperation());
        ctx.Services.AddSingleton<IConsoleFolderClient>(new PublishingFolders());
        var cut = ctx.Render<OperatePublishLayerPage>();
        cut.Find("[data-workspace-field='connectionId']").Change("conn-a");
        cut.Find("[data-workspace-field='table']").Change("hydro.streams");
        if (typed is not null)
        {
            cut.Find("[data-workspace-field='serviceName']").Input(typed);
            cut.Find("[data-workspace-field='layerName']").Input(typed);
        }

        cut.Find("[data-workspace-field='table']").Change("hydro.basins");

        Assert.Equal(expected, cut.Find("[data-workspace-field='serviceName']").GetAttribute("value"));
        Assert.Equal(expected, cut.Find("[data-workspace-field='layerName']").GetAttribute("value"));
    }

    [Fact]
    public async Task QuickPublish_PublishesInTheLinkedFolderFromQueryWithoutAnotherConfirmation()
    {
        var publish = new RecordingPublishOperation();
        using var ctx = FolderContext(publish, new PublishingAuthority());
        var nav = ctx.Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>();
        nav.NavigateTo("/operate/publishing/quick?folder=transport");
        var cut = ctx.Render<OperatePublishLayerPage>();

        Assert.Equal("folder:transport", cut.Find("[data-publish-folder]").GetAttribute("value"));
        cut.Find("[data-workspace-field='connectionId']").Change("conn-a");
        cut.Find("[data-workspace-field='table']").Change("hydro.streams");
        cut.Find("[data-workspace-publish]").Click();

        cut.WaitForAssertion(() => Assert.Single(publish.Commands));
        Assert.Equal(new OptionalString("transport"), Assert.Single(publish.Commands).FolderId);
    }

    private static BunitContext FolderContext(RecordingPublishOperation publish, PublishingAuthority authority)
    {
        var ctx = NewContext(StubOperateData.WithFixtures(), publish);
        ctx.Services.AddSingleton<IConsoleFolderClient>(new PublishingFolders());
        ctx.Services.AddSingleton<IConsoleAuthorityBindingValidator>(authority);
        return ctx;
    }

    private static Task ShowStepAsync(IRenderedComponent<PublishWizardWorkspace> cut, int step) =>
        cut.InvokeAsync(() => cut.FindComponent<PublishWizard>().Instance.CurrentChanged.InvokeAsync(step));
}
