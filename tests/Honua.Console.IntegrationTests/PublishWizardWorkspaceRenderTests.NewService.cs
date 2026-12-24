using Bunit;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed partial class PublishWizardWorkspaceRenderTests
{
    public static TheoryData<string> FailedServiceReads => ["request failed", "service list unavailable"];

    [Fact]
    public async Task Wizard_RefusesANewServiceNameInUseAndOffersThatService()
    {
        var publish = new RecordingPublishOperation();
        using var ctx = NewContext(StubOperateData.WithFixtures(), publish);
        var cut = ctx.Render<PublishWizardWorkspace>();

        NameNewService(cut, " HYDROLOGY-FS ");

        Assert.True(cut.Find("button.publish-wizard-next").HasAttribute("disabled"));
        Assert.Contains("A service with this name exists", cut.Find("[data-service-name-taken]").TextContent, StringComparison.Ordinal);

        cut.Find("[data-publish-use-existing='hydrology-fs']").Click();
        Assert.Equal("true", cut.Find("[data-publish-tree-row='hydrology-fs']").GetAttribute("aria-pressed"));
        await ContinueAsync(cut);
        await PublishStreamsAsync(cut);

        Assert.Equal("hydrology-fs", Assert.Single(publish.Commands).ServiceName);
    }

    [Fact]
    public async Task Wizard_RefusesAServiceThatWasCreatedWhileItWasOpen()
    {
        var data = StubOperateData.WithFixtures();
        var publish = new RecordingPublishOperation();
        using var ctx = NewContext(data, publish);
        var cut = ctx.Render<PublishWizardWorkspace>();
        NameNewService(cut, "parcels");
        await ContinueAsync(cut);

        data.OnServicesReadAsync = () => Task.FromResult(new OperateServicesView([ServiceNamed("Parcels")], []));
        await PublishStreamsAsync(cut);

        Assert.Empty(publish.Commands);
        Assert.Contains("A service with this name exists", cut.Find("[data-publish-result]").TextContent, StringComparison.Ordinal);
        Assert.DoesNotContain("created on publish", cut.Markup, StringComparison.Ordinal);

        cut.Find("[data-publish-use-existing='Parcels']").Click();
        await FinishAsync(cut);
        Assert.Equal("Parcels", Assert.Single(publish.Commands).ServiceName);
    }

    [Theory]
    [MemberData(nameof(FailedServiceReads))]
    public async Task Wizard_CreatesNoServiceWhileTheListCannotBeRead(string failure)
    {
        var data = StubOperateData.WithFixtures();
        var publish = new RecordingPublishOperation();
        using var ctx = NewContext(data, publish);
        var cut = ctx.Render<PublishWizardWorkspace>();
        NameNewService(cut, "parcels");
        await ContinueAsync(cut);

        data.OnServicesReadAsync = () => FailedServiceRead(failure);
        await PublishStreamsAsync(cut);

        Assert.Empty(publish.Commands);
        Assert.Contains("could not be read", cut.Find("[data-publish-result]").TextContent, StringComparison.Ordinal);
        Assert.DoesNotContain("created on publish", cut.Markup, StringComparison.Ordinal);

        data.OnServicesReadAsync = null;
        await FinishAsync(cut);
        Assert.Equal("parcels", Assert.Single(publish.Commands).ServiceName);
    }

    [Fact]
    public async Task QuickPublish_RefusesAServiceThatWasCreatedWhileItWasOpen()
    {
        var data = StubOperateData.WithFixtures();
        var publish = new RecordingPublishOperation();
        using var ctx = NewContext(data, publish);
        ctx.Services.AddSingleton<IConsoleFolderClient>(new PublishingFolders());
        var cut = ctx.Render<OperatePublishLayerPage>();
        ChooseStreams(cut, "parcels");
        cut.Find("[data-service-public-name]").Change("parcels-public");

        data.OnServicesReadAsync = () => Task.FromResult(new OperateServicesView([ServiceNamed("Parcels")], []));
        await cut.Find("[data-workspace-publish]").ClickAsync(new MouseEventArgs());

        Assert.Empty(publish.Commands);
        Assert.Contains("A service with this name exists", cut.Find("[data-publish-validation='blocking']").TextContent, StringComparison.Ordinal);

        cut.Find("[data-publish-use-existing='Parcels']").Click();
        await cut.Find("[data-workspace-publish]").ClickAsync(new MouseEventArgs());
        var command = Assert.Single(publish.Commands);
        Assert.Equal("Parcels", command.ServiceName);
        Assert.Null(command.PublicName);
        Assert.False(command.FolderId.IsSpecified);
    }

    [Theory]
    [MemberData(nameof(FailedServiceReads))]
    public async Task QuickPublish_CreatesNoServiceWhileTheListCannotBeRead(string failure)
    {
        var data = StubOperateData.WithFixtures();
        data.OnServicesReadAsync = () => FailedServiceRead(failure);
        var publish = new RecordingPublishOperation();
        using var ctx = NewContext(data, publish);
        var cut = ctx.Render<OperatePublishLayerPage>();
        ChooseStreams(cut, "hydrology-fs");

        await cut.Find("[data-workspace-publish]").ClickAsync(new MouseEventArgs());

        Assert.Empty(publish.Commands);
        Assert.Contains("could not be read", cut.Find("[data-publish-validation='blocking']").TextContent, StringComparison.Ordinal);
        Assert.Single(cut.FindAll("[data-connection-notice]"));

        data.OnServicesReadAsync = null;
        cut.Find("[data-connection-notice] button").Click();
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("[data-connection-notice]")));
        await cut.Find("[data-workspace-publish]").ClickAsync(new MouseEventArgs());
        Assert.Empty(publish.Commands);
        Assert.NotEmpty(cut.FindAll("[data-publish-use-existing='hydrology-fs']"));
    }

    [Fact]
    public async Task FirstServiceCanBeCreatedWhenOnlyTheLayersOfAConnectionCannotBeRead()
    {
        var data = StubOperateData.WithFixtures();
        data.OnServicesReadAsync = () => Task.FromResult(new OperateServicesView(
            [], [new OperateCapabilityState("Layers", "Unavailable", "GET", "Try again.")]));
        var publish = new RecordingPublishOperation();
        using var ctx = NewContext(data, publish);
        var wizard = ctx.Render<PublishWizardWorkspace>();
        NameNewService(wizard, "parcels");
        await ContinueAsync(wizard);
        await PublishStreamsAsync(wizard);
        var quick = ctx.Render<OperatePublishLayerPage>();
        ChooseStreams(quick, "streams");
        await quick.Find("[data-workspace-publish]").ClickAsync(new MouseEventArgs());

        Assert.Equal(["parcels", "streams"], publish.Commands.Select(command => command.ServiceName));
    }

    [Fact]
    public async Task Wizard_DropsARefusalWhenAnotherNameIsGiven()
    {
        var data = StubOperateData.WithFixtures();
        using var ctx = NewContext(data, new RecordingPublishOperation());
        var cut = ctx.Render<PublishWizardWorkspace>();
        NameNewService(cut, "parcels");
        await ContinueAsync(cut);
        data.OnServicesReadAsync = () => Task.FromResult(new OperateServicesView([ServiceNamed("Parcels")], []));
        await PublishStreamsAsync(cut);
        Assert.NotEmpty(cut.FindAll("[data-publish-result]"));

        await cut.InvokeAsync(() => cut.FindComponent<PublishWizard>().Instance.CurrentChanged.InvokeAsync(0));
        cut.Find("[data-new-service-name]").Input("parcels-next");
        await cut.InvokeAsync(() => cut.FindComponent<PublishWizard>().Instance.CurrentChanged.InvokeAsync(2));

        Assert.Empty(cut.FindAll("[data-publish-result]"));
        Assert.Contains("parcels-next (created on publish)", cut.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task QuickPublish_SelectsTheLinkedServiceWhenTheListIsFirstReadAtPublish()
    {
        var data = StubOperateData.WithFixtures();
        data.OnServicesReadAsync = () => FailedServiceRead("service list unavailable");
        var publish = new RecordingPublishOperation();
        using var ctx = NewContext(data, publish);
        ctx.Services.GetRequiredService<NavigationManager>().NavigateTo("/operate/publishing/quick?service=hydrology-fs");
        var cut = ctx.Render<OperatePublishLayerPage>();
        ChooseStreams(cut, "streams");

        data.OnServicesReadAsync = null;
        await cut.Find("[data-workspace-publish]").ClickAsync(new MouseEventArgs());
        Assert.Empty(publish.Commands);
        Assert.Contains("Check the service", cut.Find("[data-publish-validation='blocking']").TextContent, StringComparison.Ordinal);
        Assert.Empty(cut.FindAll("[data-publish-service-notice]"));

        await cut.Find("[data-workspace-publish]").ClickAsync(new MouseEventArgs());
        Assert.Equal("hydrology-fs", Assert.Single(publish.Commands).ServiceName);
    }

    private static void NameNewService(IRenderedComponent<PublishWizardWorkspace> cut, string name)
    {
        cut.FindAll("button.publish-segment-option")[1].Click();
        cut.Find("[data-new-service-name]").Input(name);
    }

    private static async Task PublishStreamsAsync(IRenderedComponent<PublishWizardWorkspace> cut)
    {
        cut.Find("[data-connection-picker]").Change("conn-a");
        cut.Find("[data-table-picker]").Change("hydro.streams");
        await ContinueAsync(cut);
        await FinishAsync(cut);
    }

    private static void ChooseStreams(IRenderedComponent<OperatePublishLayerPage> cut, string serviceName)
    {
        cut.Find("[data-workspace-field='connectionId']").Change("conn-a");
        cut.Find("[data-workspace-field='table']").Change("hydro.streams");
        cut.Find("[data-workspace-field='serviceName']").Input(serviceName);
    }

    private static Task<OperateServicesView> FailedServiceRead(string failure) => failure == "request failed"
        ? Task.FromException<OperateServicesView>(new HttpRequestException("Read failed"))
        : Task.FromResult(new OperateServicesView([], [new OperateCapabilityState("Services", "Unavailable", "GET", "Try again.")]));

    private static OperateServiceDetail ServiceNamed(string name) => new(name, name, "FeatureServer", "running", "server", [], [], []);
}
