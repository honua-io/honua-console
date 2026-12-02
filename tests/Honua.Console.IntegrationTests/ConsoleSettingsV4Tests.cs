using Bunit;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Components;

namespace Honua.Console.IntegrationTests;

public sealed class ConsoleSettingsV4Tests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RolloutPreservesReadOnlyValuesAndSourceEndpoints(bool enabled)
    {
        using var context = Context(new ConsoleV4Options { Enabled = enabled }, new([new("api", "Server", "Admin API version", "1", "Server runtime", false, "None", "/api/v1/admin/version")], []));
        var page = context.Render<OperateSettingsPage>();
        Assert.Equal("Server Settings", page.Find("h1").TextContent);
        Assert.Equal(["Category", "Setting", "Current value", "Scope"], page.FindAll("[data-server-info-table] th").Select(cell => cell.TextContent));
        Assert.All(page.FindAll("[data-server-info-table] thead th"), header => Assert.Equal("col", header.GetAttribute("scope")));
        Assert.Equal(["Server", "Admin API version", "1", "Server runtime"], page.FindAll("[data-server-info-table] tbody td").Select(cell => cell.TextContent));
        Assert.Single(page.FindAll("#server-configuration-heading"));
        Assert.Equal(1, context.Services.GetRequiredService<SettingsSource>().Reads);
        CatalogAdminPreview.Capture($"settings-{(enabled ? "v4" : "legacy")}", $"<div class=\"console-shell\" data-console-v4=\"{enabled.ToString().ToLowerInvariant()}\">{page.Markup}</div>");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EmptyConfigurationRetainsExistingEmptyState(bool enabled)
    {
        using var context = Context(new ConsoleV4Options { Enabled = enabled }, new([], []));
        var page = context.Render<OperateSettingsPage>();
        Assert.Contains("No additional server configuration details were reported.", page.Find("[data-server-info-empty]").TextContent);
        Assert.Empty(page.FindAll("[data-server-info-table]"));
        Assert.Empty(page.FindAll(".console-panel .console-panel"));
    }

    [Theory]
    [InlineData(false, "forbidden")]
    [InlineData(true, "forbidden")]
    [InlineData(false, "unavailable")]
    [InlineData(true, "unavailable")]
    public void UnreadableConfigurationKeepsCapabilityEvidenceAndSurfaceFiltering(bool enabled, string state)
    {
        using var context = Context(new ConsoleV4Options { Enabled = enabled }, new([], [new OperateCapabilityState("Settings", state, "GET /api/v1/admin/version", "Settings could not be read.") { StatusCode = 503 }, new("Operate", "missing", "Server binding", "No server is bound."), new("Services", "unavailable", "Services contract", "Unrelated Services diagnostic.")]));
        var page = context.Render<OperateSettingsPage>();
        Assert.Contains(state, page.Markup);
        Assert.Contains("Settings could not be read.", page.Markup);
        Assert.Contains("GET /api/v1/admin/version", page.Markup);
        Assert.Contains("No server is bound.", page.Markup);
        Assert.DoesNotContain("Unrelated Services diagnostic.", page.Markup);
        Assert.Empty(page.FindAll("[data-server-info-table]"));
        Assert.Empty(page.FindAll(".console-panel .console-panel"));
        Assert.Empty(page.FindAll("#server-configuration-heading"));
    }

    [Theory]
    [InlineData("legacy", "Unavailable", null)]
    [InlineData("v4", "Unavailable", null)]
    [InlineData("legacy", "Unsupported", 200)]
    [InlineData("v4", "Unsupported", 200)]
    public void IncompleteReadsOfferRetryWithoutClientInternalText(string layout, string state, int? status)
    {
        var failed = new OperateSettingsView([], [
            new OperateCapabilityState("Settings", state, "GET /api/v1/admin/version", "TypeError: Failed to fetch") { StatusCode = status },
            new OperateCapabilityState("Settings", state, "GET /api/v1/admin/license", "Path: $.data | LineNumber: 0") { StatusCode = status }]);
        var reads = 0;
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddSingleton(new ConsoleV4Options { Enabled = layout == "v4" });
        context.Services.AddSingleton<IOperateTransitionDataSource>(new DelayedSettingsSource(_ =>
            Task.FromResult(++reads == 1 ? failed : new OperateSettingsView([], []))));

        var page = context.Render<OperateSettingsPage>();

        Assert.Contains("Could not read server info", page.Find("[data-connection-notice]").TextContent);
        Assert.DoesNotContain("Failed to fetch", page.Markup);
        Assert.DoesNotContain("LineNumber", page.Markup);
        Assert.Empty(page.FindAll("[data-server-info-empty],[data-server-info-table]"));
        page.Find("[data-connection-notice] button").Click();
        Assert.Equal(2, reads);
        Assert.Empty(page.FindAll("[data-connection-notice]"));
        Assert.Single(page.FindAll("[data-server-info-empty]"));
    }

    [Theory]
    [InlineData("https://honua.example/")]
    [InlineData("https://honua.example/console/")]
    public void ApiKeySettingsLinkPreservesTheHostMount(string baseUri)
    {
        using var context = Context(new ConsoleV4Options { Enabled = true }, new([], []));
        context.Services.AddSingleton<NavigationManager>(new HostedNavigationManager(baseUri));
        var page = context.Render<OperateSettingsPage>();
        var link = page.FindAll("a").First(anchor => anchor.TextContent.Trim() == "API Keys");
        Assert.Equal(baseUri + "operate/settings/api-keys", new Uri(new Uri(baseUri), link.GetAttribute("href")!).AbsoluteUri);
    }

    [Theory]
    [InlineData("https://honua.example/")]
    [InlineData("https://honua.example/console/")]
    public void ApiKeySettingsBreadcrumbPreservesTheHostMount(string baseUri)
    {
        using var context = new BunitContext();
        context.Services.AddSingleton<NavigationManager>(new HostedNavigationManager(baseUri));
        var page = context.Render<OperateApiKeysPage>();
        var link = page.FindAll("a").Single(anchor => anchor.TextContent == "Settings");
        Assert.Equal(baseUri + "operate/settings", new Uri(new Uri(baseUri), link.GetAttribute("href")!).AbsoluteUri);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PendingReadDoesNotClaimConfigurationIsEmpty(bool enabled)
    {
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddSingleton(new ConsoleV4Options { Enabled = enabled });
        var response = new TaskCompletionSource<OperateSettingsView>();
        context.Services.AddSingleton<IOperateTransitionDataSource>(new DelayedSettingsSource(_ => response.Task));

        var page = context.Render<OperateSettingsPage>();

        Assert.Contains("Reading server information", page.Find("[data-server-info-loading]").TextContent);
        Assert.Empty(page.FindAll("[data-server-info-empty],[data-server-info-table]"));
        response.SetResult(new([], []));
        page.WaitForAssertion(() =>
        {
            Assert.Empty(page.FindAll("[data-server-info-loading]"));
            Assert.Single(page.FindAll("[data-server-info-empty]"));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FailedReadCanRetryWithoutExposingExceptionDetails(bool enabled)
    {
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddSingleton(new ConsoleV4Options { Enabled = enabled });
        var reads = 0;
        context.Services.AddSingleton<IOperateTransitionDataSource>(new DelayedSettingsSource(_ => ++reads == 1
            ? Task.FromException<OperateSettingsView>(new HttpRequestException("private diagnostic"))
            : Task.FromResult(new OperateSettingsView([], []))));

        var page = context.Render<OperateSettingsPage>();

        Assert.Contains("Could not read server info", page.Find("[data-connection-notice]").TextContent);
        Assert.DoesNotContain("private diagnostic", page.Markup);
        Assert.Empty(page.FindAll("[data-server-info-empty],[data-server-info-table]"));
        page.Find("[data-connection-notice] button").Click();
        Assert.Equal(2, reads);
        Assert.Empty(page.FindAll("[data-connection-notice]"));
        Assert.Single(page.FindAll("[data-server-info-empty]"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LeavingSettingsCancelsThePendingRead(bool enabled)
    {
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddSingleton(new ConsoleV4Options { Enabled = enabled });
        var response = new TaskCompletionSource<OperateSettingsView>();
        CancellationToken requestToken = default;
        context.Services.AddSingleton<IOperateTransitionDataSource>(new DelayedSettingsSource(token =>
        {
            requestToken = token;
            return response.Task;
        }));
        context.Render<OperateSettingsPage>();

        await context.DisposeComponentsAsync();

        Assert.True(requestToken.IsCancellationRequested);
        response.SetException(new OperationCanceledException(requestToken));
        await context.Renderer.Dispatcher.InvokeAsync(() => Task.CompletedTask);
        Assert.False(context.Renderer.UnhandledException.IsCompleted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PendingRetryRetainsFailureAndPreventsDuplicateReads(bool enabled)
    {
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddSingleton(new ConsoleV4Options { Enabled = enabled });
        var retry = new TaskCompletionSource<OperateSettingsView>();
        var reads = 0;
        context.Services.AddSingleton<IOperateTransitionDataSource>(new DelayedSettingsSource(_ => ++reads == 1
            ? Task.FromException<OperateSettingsView>(new HttpRequestException("initial failure"))
            : retry.Task));
        var page = context.Render<OperateSettingsPage>();
        var pendingClick = page.Find("[data-connection-notice] button").ClickAsync(new());

        Assert.Contains("Could not read server info", page.Find("[data-connection-notice]").TextContent);
        Assert.Contains("Reading server information", page.Find("[data-server-info-loading]").TextContent);
        Assert.Empty(page.FindAll("[data-server-info-empty],[data-server-info-table]"));
        await page.Find("[data-connection-notice] button").ClickAsync(new());
        Assert.Equal(2, reads);
        retry.SetException(new HttpRequestException("private retry diagnostic"));
        await pendingClick;

        Assert.Single(page.FindAll("[data-connection-notice]"));
        Assert.DoesNotContain("private retry diagnostic", page.Markup);
        Assert.Empty(page.FindAll("[data-server-info-empty],[data-server-info-table]"));
        Assert.False(page.Find("[data-connection-notice] button").HasAttribute("disabled"));
        Assert.Null(page.Find("[data-connection-notice] button").GetAttribute("aria-disabled"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RetryPreservesReturnedCapabilityEvidenceWithoutClaimingEmptyConfiguration(bool enabled)
    {
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddSingleton(new ConsoleV4Options { Enabled = enabled });
        var reads = 0;
        context.Services.AddSingleton<IOperateTransitionDataSource>(new DelayedSettingsSource(_ => ++reads == 1
            ? Task.FromException<OperateSettingsView>(new HttpRequestException("initial failure"))
            : Task.FromResult(new OperateSettingsView([], [
                new("Settings", "forbidden", "GET /api/v1/admin/version", "Settings access is denied."),
                new("Services", "unavailable", "Services contract", "Unrelated Services diagnostic.")]))));
        var page = context.Render<OperateSettingsPage>();

        page.Find("[data-connection-notice] button").Click();

        Assert.Equal(2, reads);
        Assert.Empty(page.FindAll("[data-connection-notice],[data-server-info-empty],[data-server-info-table]"));
        Assert.Contains("forbidden", page.Markup);
        Assert.Contains("GET /api/v1/admin/version", page.Markup);
        Assert.Contains("Settings access is denied.", page.Markup);
        Assert.DoesNotContain("Unrelated Services diagnostic.", page.Markup);
    }

    private sealed class DelayedSettingsSource(Func<CancellationToken, Task<OperateSettingsView>> read) : IOperateTransitionDataSource
    {
        public Task<OperateSettingsView> GetSettingsViewAsync(CancellationToken cancellationToken = default) => read(cancellationToken);
        public Task<OperateTransitionWorkspace> GetWorkspaceAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<OperateConnectionSummary?> FindConnectionAsync(string connectionId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<OperateResourceEditPreview?> FindResourceEditAsync(string resourceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<OperateServiceDetail?> FindServiceAsync(string serviceName, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class HostedNavigationManager : NavigationManager
    {
        public HostedNavigationManager(string baseUri) => Initialize(baseUri, baseUri);
    }

    private static BunitContext Context(ConsoleV4Options options, OperateSettingsView view)
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddSingleton(options);
        context.Services.AddSingleton(new SettingsSource(view));
        context.Services.AddSingleton<IOperateTransitionDataSource>(provider => provider.GetRequiredService<SettingsSource>());
        return context;
    }

    private sealed class SettingsSource(OperateSettingsView view) : IOperateTransitionDataSource
    {
        public int Reads { get; private set; }
        public Task<OperateSettingsView> GetSettingsViewAsync(CancellationToken cancellationToken = default)
        {
            Reads++;
            return Task.FromResult(view);
        }
        public Task<OperateTransitionWorkspace> GetWorkspaceAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<OperateConnectionSummary?> FindConnectionAsync(string connectionId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<OperateResourceEditPreview?> FindResourceEditAsync(string resourceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<OperateServiceDetail?> FindServiceAsync(string serviceName, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
