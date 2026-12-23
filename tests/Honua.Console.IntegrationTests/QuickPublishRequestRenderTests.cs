using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed class QuickPublishRequestRenderTests
{
    [Theory]
    [InlineData(false, "")]
    [InlineData(true, "")]
    [InlineData(false, "conn-b")]
    [InlineData(true, "conn-b")]
    public async Task AuthorityCaptureKeepsTheSubmittedConnectionAndForm(bool enabled, string nextConnection)
    {
        using var ctx = new BunitContext();
        var (authority, publish) = Register(ctx, enabled);
        var cut = ctx.Render<OperatePublishLayerPage>();
        cut.Find("[data-workspace-field='connectionId']").Change("conn-a");
        cut.Find("[data-workspace-field='table']").Change("hydro.streams");
        cut.Find("[data-workspace-field='serviceName']").Input("reviewed-service");
        cut.Find("[data-workspace-field='layerName']").Input("reviewed-layer");

        var pending = cut.InvokeAsync(() => cut.Find("[data-workspace-publish]").ClickAsync(new MouseEventArgs()));
        cut.WaitForAssertion(() => Assert.Equal(1, authority.Captures));
        cut.Find("[data-workspace-field='connectionId']").Change(nextConnection);
        cut.Find("[data-workspace-field='serviceName']").Input("edited-service");
        cut.Find("[data-workspace-field='layerName']").Input("edited-layer");
        authority.Completion.SetResult("reviewed-environment");
        await pending;

        var command = Assert.Single(publish.Commands);
        Assert.Equal("conn-a", command.ConnectionId);
        Assert.Equal("hydro", command.Schema);
        Assert.Equal("streams", command.Table);
        Assert.Equal("reviewed-service", command.ServiceName);
        Assert.Equal("reviewed-layer", command.LayerName);
        Assert.Equal("reviewed-environment", command.AuthorityBinding);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LeavingDuringAuthorityCaptureDoesNotPublish(bool enabled)
    {
        using var ctx = new BunitContext();
        var (authority, publish) = Register(ctx, enabled);
        var page = ctx.Render<OperatePublishLayerPage>();
        page.Find("[data-workspace-field='connectionId']").Change("conn-a");
        page.Find("[data-workspace-field='table']").Change("hydro.streams");
        page.Find("[data-workspace-field='serviceName']").Input("reviewed-service");
        page.Find("[data-workspace-field='layerName']").Input("reviewed-layer");
        var pending = page.Find("[data-workspace-publish]").ClickAsync(new MouseEventArgs());
        page.WaitForAssertion(() => Assert.Equal(1, authority.Captures));

        await ctx.DisposeComponentsAsync();
        authority.Completion.SetResult("reviewed-environment");
        await pending;

        Assert.Empty(publish.Commands);
    }

    [Fact]
    public void ConnectionChosenWhileServicesLoadSurvivesTheFirstParameterPass()
    {
        using var ctx = new BunitContext();
        var connections = new SlowServicesConnections();
        Register(ctx, enabled: false, connections);
        var page = ctx.Render<OperatePublishLayerPage>();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("[data-workspace-field='connectionId'] option[value='conn-a']")));

        page.Find("[data-workspace-field='connectionId']").Change("conn-a");
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("[data-workspace-field='table'] option[value='hydro.streams']")));
        page.Find("[data-workspace-field='table']").Change("hydro.streams");
        var existing = new OperateServiceDetail("hydro", "Hydro", "FeatureServer", "Running", "server", [], [], []);
        page.InvokeAsync(() => connections.Services.SetResult(new OperateServicesView([existing], [])));

        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("[data-publish-service-select] option[value='hydro']")));
        Assert.Equal("conn-a", page.Find("[data-workspace-field='connectionId']").GetAttribute("value"));
        Assert.Equal("hydro.streams", page.Find("[data-workspace-field='table']").GetAttribute("value"));
    }

    [Fact]
    public void QueryChangeWhileServicesLoadReplacesTheChosenConnection()
    {
        using var ctx = new BunitContext();
        var connections = new SlowServicesConnections();
        Register(ctx, enabled: false, connections);
        var navigation = ctx.Services.GetRequiredService<NavigationManager>();
        var page = ctx.Render<OperatePublishLayerPage>();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("[data-workspace-field='connectionId'] option[value='conn-a']")));
        page.Find("[data-workspace-field='connectionId']").Change("conn-a");

        navigation.NavigateTo("/operate/publishing/quick?connectionId=conn-b");
        page.Render();
        var existing = new OperateServiceDetail("hydro", "Hydro", "FeatureServer", "Running", "server", [], [], []);
        page.InvokeAsync(() => connections.Services.SetResult(new OperateServicesView([existing], [])));

        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("[data-publish-service-select] option[value='hydro']")));
        Assert.Equal("conn-b", page.Find("[data-workspace-field='connectionId']").GetAttribute("value"));
    }

    [Fact]
    public async Task NewServiceNameMatchingAnExistingServiceIsBlocked()
    {
        using var ctx = new BunitContext();
        var (authority, publish) = Register(ctx, enabled: false, new ExistingServicesConnections());
        var page = ctx.Render<OperatePublishLayerPage>();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("[data-publish-service-select] option[value='hydro']")));
        page.Find("[data-workspace-field='connectionId']").Change("conn-a");
        page.Find("[data-workspace-field='table']").Change("hydro.streams");
        page.Find("[data-workspace-field='serviceName']").Input(" HYDRO ");
        page.Find("[data-workspace-field='layerName']").Input("streams");

        await page.InvokeAsync(() => page.Find("[data-workspace-publish]").ClickAsync(new MouseEventArgs()));

        Assert.Equal(
            "A service with this name exists. Choose it from the list to add a layer to it, or pick another name.",
            page.Find("[data-publish-validation='blocking'] li").TextContent);
        Assert.Equal(0, authority.Captures);
        Assert.Empty(publish.Commands);
    }

    [Fact]
    public async Task ChoosingTheExistingServiceFromTheListPublishesIntoIt()
    {
        using var ctx = new BunitContext();
        var (authority, publish) = Register(ctx, enabled: false, new ExistingServicesConnections());
        var page = ctx.Render<OperatePublishLayerPage>();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("[data-publish-service-select] option[value='hydro']")));
        page.Find("[data-workspace-field='connectionId']").Change("conn-a");
        page.Find("[data-workspace-field='table']").Change("hydro.streams");
        page.Find("[data-publish-service-select]").Change("hydro");
        page.Find("[data-workspace-field='layerName']").Input("streams");

        var pending = page.InvokeAsync(() => page.Find("[data-workspace-publish]").ClickAsync(new MouseEventArgs()));
        page.WaitForAssertion(() => Assert.Equal(1, authority.Captures));
        authority.Completion.SetResult("reviewed-environment");
        await pending;

        Assert.Empty(page.FindAll("[data-publish-validation='blocking']"));
        Assert.Equal("hydro", Assert.Single(publish.Commands).ServiceName);
    }

    [Fact]
    public async Task OpeningTheFormFromAServicePublishesIntoThatService()
    {
        using var ctx = new BunitContext();
        var (authority, publish) = Register(ctx, enabled: false, new ExistingServicesConnections());
        ctx.Services.GetRequiredService<NavigationManager>().NavigateTo("/operate/publishing/quick?service=hydro");
        var page = ctx.Render<OperatePublishLayerPage>();

        page.WaitForAssertion(() => Assert.Equal("hydro", page.Find("[data-publish-service-select]").GetAttribute("value")));
        Assert.Empty(page.FindAll("[data-workspace-field='serviceName']"));
        page.Find("[data-workspace-field='connectionId']").Change("conn-a");
        page.Find("[data-workspace-field='table']").Change("hydro.streams");
        var pending = page.InvokeAsync(() => page.Find("[data-workspace-publish]").ClickAsync(new MouseEventArgs()));
        page.WaitForAssertion(() => Assert.Equal(1, authority.Captures));
        authority.Completion.SetResult("reviewed-environment");
        await pending;

        Assert.Equal("hydro", Assert.Single(publish.Commands).ServiceName);
    }

    [Fact]
    public void OpeningTheFormFromAServiceThatIsNotListedSaysSo()
    {
        using var ctx = new BunitContext();
        Register(ctx, enabled: false, new ExistingServicesConnections());
        ctx.Services.GetRequiredService<NavigationManager>().NavigateTo("/operate/publishing/quick?service=removed");
        var page = ctx.Render<OperatePublishLayerPage>();

        page.WaitForAssertion(() => Assert.Contains("removed", page.Find("[data-publish-service-notice]").TextContent, StringComparison.Ordinal));
        page.Find("[data-publish-service-select]").Change("hydro");

        Assert.Empty(page.FindAll("[data-publish-service-notice]"));
    }

    [Fact]
    public void OpeningTheFormFromAServiceSelectsItOnceTheServicesCanBeRead()
    {
        using var ctx = new BunitContext();
        var server = new UnreadableUntilRetry();
        Register(ctx, enabled: false, server);
        ctx.Services.GetRequiredService<NavigationManager>().NavigateTo("/operate/publishing/quick?service=hydro");
        var page = ctx.Render<OperatePublishLayerPage>();
        page.WaitForAssertion(() => Assert.Contains("could not be read", page.Find("[data-publish-service-notice]").TextContent, StringComparison.Ordinal));

        server.Readable = true;
        page.FindAll("button").Single(button => button.TextContent.Trim() == "Try again").Click();

        page.WaitForAssertion(() => Assert.Equal("hydro", page.Find("[data-publish-service-select]").GetAttribute("value")));
        Assert.Empty(page.FindAll("[data-publish-service-notice]"));
    }

    [Fact]
    public void OpeningTheFormAgainWithoutAServiceStartsANewOne()
    {
        using var ctx = new BunitContext();
        Register(ctx, enabled: false, new ExistingServicesConnections());
        var navigation = ctx.Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("/operate/publishing/quick?service=hydro");
        var page = ctx.Render<OperatePublishLayerPage>();
        page.WaitForAssertion(() => Assert.Equal("hydro", page.Find("[data-publish-service-select]").GetAttribute("value")));

        navigation.NavigateTo("/operate/publishing/quick");
        page.Render();

        page.WaitForAssertion(() => Assert.Equal(string.Empty, page.Find("[data-workspace-field='serviceName']").GetAttribute("value") ?? string.Empty));
    }

    private static (DeferredAuthority Authority, RecordingPublish Publish) Register(BunitContext ctx, bool enabled) =>
        Register(ctx, enabled, new Connections());

    private static (DeferredAuthority Authority, RecordingPublish Publish) Register(BunitContext ctx, bool enabled, IOperateTransitionDataSource connections)
    {
        ctx.AddConsoleNotifications();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = enabled });
        var authority = new DeferredAuthority();
        var publish = new RecordingPublish();
        ctx.Services.AddSingleton(connections);
        ctx.Services.AddSingleton<IServiceLayerPublishOperation>(publish);
        ctx.Services.AddSingleton<IConsoleAuthorityBindingValidator>(authority);
        return (authority, publish);
    }

    private sealed class DeferredAuthority : IConsoleAuthorityBindingValidator
    {
        public TaskCompletionSource<string?> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Captures { get; private set; }
        public Task<string?> CaptureAsync(CancellationToken cancellationToken = default)
        {
            Captures++;
            return Completion.Task;
        }
        public Task<bool> IsCurrentAsync(string binding, CancellationToken cancellationToken = default) => Task.FromResult(true);
    }

    private sealed class RecordingPublish : IServiceLayerPublishOperation
    {
        public List<ServiceLayerPublishCommand> Commands { get; } = [];
        public Task<IReadOnlyList<ServiceLayerPublishTable>> ListTablesAsync(string connectionId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ServiceLayerPublishTable>>([new() { Schema = "hydro", Table = "streams", GeometryType = "LineString" }]);
        public Task<ServiceLayerPublishResult> PublishAsync(ServiceLayerPublishCommand command, CancellationToken cancellationToken = default)
        {
            Commands.Add(command);
            return Task.FromResult(new ServiceLayerPublishResult { Succeeded = true, State = "Published" });
        }
    }

    private sealed class Connections : IOperateTransitionDataSource
    {
        public Task<OperateTransitionWorkspace> GetWorkspaceAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new OperateTransitionWorkspace(
                [new("conn-a", "A", "postgis", "a.db", "svc", "Connected", "now", null),
                 new("conn-b", "B", "postgis", "b.db", "svc", "Connected", "now", null)], [], [], [], []));
        public Task<OperateConnectionSummary?> FindConnectionAsync(string connectionId, CancellationToken cancellationToken = default) => Task.FromResult<OperateConnectionSummary?>(null);
        public Task<OperateResourceEditPreview?> FindResourceEditAsync(string resourceId, CancellationToken cancellationToken = default) => Task.FromResult<OperateResourceEditPreview?>(null);
        public Task<OperateServiceDetail?> FindServiceAsync(string serviceName, CancellationToken cancellationToken = default) => Task.FromResult<OperateServiceDetail?>(null);
    }

    private sealed class SlowServicesConnections : IOperateTransitionDataSource
    {
        private readonly Connections _connections = new();
        public TaskCompletionSource<OperateServicesView> Services { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<OperateServicesView> GetServicesViewAsync(CancellationToken cancellationToken = default) => Services.Task;
        public Task<OperateTransitionWorkspace> GetWorkspaceAsync(CancellationToken cancellationToken = default) => _connections.GetWorkspaceAsync(cancellationToken);
        public Task<OperateConnectionSummary?> FindConnectionAsync(string connectionId, CancellationToken cancellationToken = default) => Task.FromResult<OperateConnectionSummary?>(null);
        public Task<OperateResourceEditPreview?> FindResourceEditAsync(string resourceId, CancellationToken cancellationToken = default) => Task.FromResult<OperateResourceEditPreview?>(null);
        public Task<OperateServiceDetail?> FindServiceAsync(string serviceName, CancellationToken cancellationToken = default) => Task.FromResult<OperateServiceDetail?>(null);
    }

    private sealed class UnreadableUntilRetry : IOperateTransitionDataSource
    {
        private readonly ExistingServicesConnections _readable = new();
        public bool Readable { get; set; }
        public Task<OperateServicesView> GetServicesViewAsync(CancellationToken cancellationToken = default) =>
            Readable ? _readable.GetServicesViewAsync(cancellationToken) : Task.FromResult(new OperateServicesView([], [Unavailable("Services")]));
        public Task<OperateTransitionWorkspace> GetWorkspaceAsync(CancellationToken cancellationToken = default) =>
            Readable ? _readable.GetWorkspaceAsync(cancellationToken) : Task.FromResult(new OperateTransitionWorkspace([], [], [], [], [Unavailable("Connections")]));
        public Task<OperateConnectionSummary?> FindConnectionAsync(string connectionId, CancellationToken cancellationToken = default) => Task.FromResult<OperateConnectionSummary?>(null);
        public Task<OperateResourceEditPreview?> FindResourceEditAsync(string resourceId, CancellationToken cancellationToken = default) => Task.FromResult<OperateResourceEditPreview?>(null);
        public Task<OperateServiceDetail?> FindServiceAsync(string serviceName, CancellationToken cancellationToken = default) => Task.FromResult<OperateServiceDetail?>(null);
        private static OperateCapabilityState Unavailable(string surface) => new(surface, "Unavailable", "GET", "Try again.");
    }

    private sealed class ExistingServicesConnections : IOperateTransitionDataSource
    {
        private readonly Connections _connections = new();
        public Task<OperateServicesView> GetServicesViewAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new OperateServicesView([new OperateServiceDetail("hydro", "Hydro", "FeatureServer", "Running", "server", [], [], [])], []));
        public Task<OperateTransitionWorkspace> GetWorkspaceAsync(CancellationToken cancellationToken = default) => _connections.GetWorkspaceAsync(cancellationToken);
        public Task<OperateConnectionSummary?> FindConnectionAsync(string connectionId, CancellationToken cancellationToken = default) => Task.FromResult<OperateConnectionSummary?>(null);
        public Task<OperateResourceEditPreview?> FindResourceEditAsync(string resourceId, CancellationToken cancellationToken = default) => Task.FromResult<OperateResourceEditPreview?>(null);
        public Task<OperateServiceDetail?> FindServiceAsync(string serviceName, CancellationToken cancellationToken = default) => Task.FromResult<OperateServiceDetail?>(null);
    }
}
