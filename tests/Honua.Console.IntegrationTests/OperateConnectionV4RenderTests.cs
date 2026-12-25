using static Honua.Console.IntegrationTests.ConnectionRenderTestSupport;
using Bunit;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

namespace Honua.Console.IntegrationTests;

public sealed class OperateConnectionV4RenderTests
{
    [Theory]
    [InlineData(true, "/")]
    [InlineData(true, "/console/")]
    public void InventoryUsesStableEncodedConnectionLinks(bool enabled, string mount)
    {
        using var context = Context(enabled, mount);
        var registry = context.Services.GetRequiredService<ConsoleAgentContextRegistry>();
        var page = context.Render<OperateConnectionsPage>();
        var link = page.Find("tbody a");
        Assert.Equal(mount + "operate/connections/connection%20a", link.GetAttribute("href"));
        Assert.Equal("Production database", link.TextContent);
        Assert.Equal(enabled ? 1 : 0, page.FindAll("section.console-panel[aria-labelledby]").Count);
        Assert.Equal(enabled ? "/operate/connections" : "/", registry.Current.Route);
        if (enabled)
        {
            var entity = Assert.Single(registry.Current.Entities);
            Assert.Equal(ConsoleAgentEntityKind.Connection, entity.Kind);
            Assert.Equal(Connection.Id, entity.Id);
            Assert.Equal("/operate/connections/connection%20a", ConsoleAgentRoutes.ForEntity(entity));
            if (mount == "/console/") CatalogAdminPreview.Capture("data-connections", page.Markup);
        }
    }

    [Fact]
    public void InventoryOffersObjectStorageAndBrowsesOnlyBucketConnections()
    {
        const string bucketId = "6f1b2c9e-0000-4000-8000-000000000003";
        using var context = Context(true, "/console/");
        context.Services.AddSingleton<IOperateTransitionDataSource>(new Source
        {
            Connections = [Connection, Connection with { Id = bucketId, Name = "Imagery", Provider = "aws-s3" }]
        });

        var page = context.Render<OperateConnectionsPage>();

        Assert.Equal("/console/operate/connections/new", page.Find("[data-add-connection]").GetAttribute("href"));
        var browse = Assert.Single(page.FindAll("[data-browse-bucket]"));
        Assert.Equal($"/console/operate/connections/{bucketId}/objects", browse.GetAttribute("href"));
    }

    [Fact]
    public void LegacyAddConnectionLinksToObjectStorage()
    {
        using var context = Context(false, "/console/");
        context.JSInterop.Mode = JSRuntimeMode.Loose;

        var page = context.Render<OperateConnectionNewPage>();

        Assert.Equal("/console/operate/connections/new/object-storage", page.Find("[data-add-object-storage]").GetAttribute("href"));
    }

    [Theory]
    [InlineData(true, "/")]
    [InlineData(true, "/console/")]
    public void DetailDeepLinkSelectsStableEntityAndRetainsTesting(bool enabled, string mount)
    {
        using var context = Context(enabled, mount);
        context.Services.GetRequiredService<NavigationManager>().NavigateTo("operate/connections/connection%20a");
        var registry = context.Services.GetRequiredService<ConsoleAgentContextRegistry>();
        var page = context.Render<OperateConnectionDetailPage>(parameters => parameters.Add(p => p.ConnectionId, Connection.Id));
        Assert.Equal(Connection.Name, page.Find("h1").TextContent);
        Assert.Equal(enabled ? 2 : 0, page.FindAll("section.console-panel[aria-labelledby]").Count);
        if (enabled)
        {
            var entity = Assert.Single(registry.Current.Entities);
            Assert.Equal(Connection.Id, entity.Id);
            Assert.Equal("/operate/connections/connection%20a", registry.Current.Route);
            Assert.Equal(registry.Current.Route, ConsoleAgentRoutes.ForEntity(entity));
            if (mount == "/console/") CatalogAdminPreview.Capture("data-connection-detail", page.Markup);
        }
        page.Find("button").Click();
        page.WaitForAssertion(() => Assert.Contains("Connection test", page.Markup));
        Assert.Equal(0, registry.Current.Unsaved.PendingOperationCount);
        if (enabled && mount == "/console/") CatalogAdminPreview.Capture("data-connection-detail-tested", page.Markup);
    }

    [Theory]
    [InlineData(false, "Untested", false)]
    [InlineData(true, "Untested", false)]
    [InlineData(false, "Unknown", false)]
    [InlineData(true, "Unknown", false)]
    [InlineData(false, "Passed", true)]
    [InlineData(true, "Passed", true)]
    [InlineData(false, "Healthy", true)]
    [InlineData(true, "Healthy", true)]
    public void EmptyDiagnosticReportsSuccessOnlyForPassedTests(bool enabled, string status, bool passed)
    {
        using var context = Context(enabled);
        context.Services.AddSingleton<IOperateTransitionDataSource>(new Source
        {
            Connections = [Connection with { Status = status }]
        });
        context.Services.AddSingleton<IConsoleConnectionCreateOperation>(new Operations
        {
            Detail = new() { ConnectionId = Connection.Id, Name = Connection.Name, SavedAfterLastTest = false }
        });
        var page = context.Render<OperateConnectionDetailPage>(parameters => parameters.Add(p => p.ConnectionId, Connection.Id));

        const string success = "The latest connection test passed without an operator action.";
        const string unavailable = "No connection test result is available. Test the connection to check its health.";
        Assert.Contains(passed ? success : unavailable, page.Markup);
        Assert.DoesNotContain(passed ? unavailable : success, page.Markup);
    }

    [Fact]
    public void ABucketWithoutConnectionSettingsShowsItsPassedTestAsCurrent()
    {
        using var context = Context(true);
        context.Services.AddSingleton<IOperateTransitionDataSource>(new Source
        {
            Connections = [Connection with { Status = "Passed", Provider = "aws-s3" }]
        });

        var page = context.Render<OperateConnectionDetailPage>(parameters => parameters.Add(p => p.ConnectionId, Connection.Id));

        Assert.Contains("The latest connection test passed without an operator action.", page.Markup, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/console/")]
    public void DiagnosticsContextPreservesDeepLinkRoute(string mount)
    {
        using var context = Context(true, mount);
        context.Services.GetRequiredService<NavigationManager>().NavigateTo("operate/connections/connection%20a/diagnostics");
        context.Render<OperateConnectionDetailPage>(parameters => parameters.Add(p => p.ConnectionId, Connection.Id));
        Assert.Equal("/operate/connections/connection%20a/diagnostics", context.Services.GetRequiredService<ConsoleAgentContextRegistry>().Current.Route);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InventoryAndDetailExposePendingLoad(bool detail)
    {
        using var context = Context(true);
        var source = new Source { Load = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        context.Services.AddSingleton<IOperateTransitionDataSource>(source);
        var registry = context.Services.GetRequiredService<ConsoleAgentContextRegistry>();
        if (detail)
        {
            var page = context.Render<OperateConnectionDetailPage>(p => p.Add(c => c.ConnectionId, Connection.Id));
            Assert.Equal(1, registry.Current.Unsaved.PendingOperationCount);
            source.Load.SetResult(new([Connection], [], [], [], []));
            page.WaitForAssertion(() => Assert.Equal(0, registry.Current.Unsaved.PendingOperationCount));
        }
        else
        {
            var page = context.Render<OperateConnectionsPage>();
            Assert.Equal(1, registry.Current.Unsaved.PendingOperationCount);
            source.Load.SetResult(new([Connection], [], [], [], []));
            page.WaitForAssertion(() => Assert.Equal(0, registry.Current.Unsaved.PendingOperationCount));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DisposedConnectionTestDoesNotStartAnotherRead(bool enabled)
    {
        using var context = Context(enabled);
        var operations = new Operations();
        var source = new Source();
        context.Services.AddSingleton<IConsoleConnectionCreateOperation>(operations);
        context.Services.AddSingleton<IOperateTransitionDataSource>(source);
        var page = context.Render<OperateConnectionDetailPage>(p => p.Add(c => c.ConnectionId, Connection.Id));
        Assert.Equal(1, source.Loads);
        var pending = page.Find("button").ClickAsync(new());

        await context.DisposeComponentsAsync();
        operations.Test.SetResult(ConsoleConnectionTestOutcome.MissingBinding("Completed after leaving"));
        await pending;

        Assert.Equal([Connection.Id], operations.TestedConnections);
        Assert.Equal(1, source.Loads);
    }

    [Fact]
    public void DetailPublishesPendingTestUntilCompletion()
    {
        using var context = Context(true);
        var ops = new Operations();
        context.Services.AddSingleton<IConsoleConnectionCreateOperation>(ops);
        var registry = context.Services.GetRequiredService<ConsoleAgentContextRegistry>();
        var page = context.Render<OperateConnectionDetailPage>(p => p.Add(c => c.ConnectionId, Connection.Id));
        page.Find("button").Click();
        Assert.Equal(1, registry.Current.Unsaved.PendingOperationCount);
        ops.Test.SetResult(ConsoleConnectionTestOutcome.MissingBinding("Fixture"));
        page.WaitForAssertion(() => Assert.Equal(0, registry.Current.Unsaved.PendingOperationCount));
    }

    [Fact]
    public async Task NewConnectionRetainsEarlyEditAndCountsBothLoadsTestAndCreate()
    {
        using var context = Context(true);
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        var ops = new Operations { Providers = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var source = new Source { Load = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        context.Services.AddSingleton<IConsoleConnectionCreateOperation>(ops);
        context.Services.AddSingleton<IOperateTransitionDataSource>(source);
        var registry = context.Services.GetRequiredService<ConsoleAgentContextRegistry>();
        var page = context.Render<OperateConnectionNewPage>();
        Assert.Equal(1, registry.Current.Unsaved.PendingOperationCount);
        page.Find("input[placeholder='prod-postgis']").Input("early-name");
        Assert.Equal(1, registry.Current.Unsaved.ChangedFieldCount);
        ops.Providers.SetResult(new() { InstalledProviders = ["postgis"] });
        await source.Requested.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, registry.Current.Unsaved.PendingOperationCount);
        source.Load.SetResult(new([], [], [], [], []));
        page.WaitForAssertion(() => Assert.Equal(0, registry.Current.Unsaved.PendingOperationCount));
        Assert.Equal(1, registry.Current.Unsaved.ChangedFieldCount);
        await page.InvokeAsync(() => page.Find("input[type=password]").Input("fixture-password"));
        await page.InvokeAsync(() => page.Find("input[placeholder='db-prod.honua.internal']").Input("db.example"));
        await page.InvokeAsync(() => page.Find("input[placeholder='honua_geo']").Input("spatial"));
        await page.InvokeAsync(() => page.Find("input[placeholder='honua_reader']").Input("reader"));
        page.FindAll("button").Single(b => b.TextContent.Trim() == "Test connection").Click();
        Assert.Equal(1, registry.Current.Unsaved.PendingOperationCount);
        ops.Test.SetResult(ConsoleConnectionTestOutcome.MissingBinding("Fixture"));
        page.WaitForAssertion(() => Assert.Equal(0, registry.Current.Unsaved.PendingOperationCount));
        CatalogAdminPreview.Capture("data-connection-new-tested", page.Markup);
        page.FindAll("button").Single(b => b.TextContent.Trim() == "Create connection").Click();
        Assert.Equal(1, registry.Current.Unsaved.PendingOperationCount);
        ops.Create.SetResult(ConsoleConnectionCreateResult.MissingBinding("Fixture"));
        page.WaitForAssertion(() => Assert.Equal(0, registry.Current.Unsaved.PendingOperationCount));
        CatalogAdminPreview.Capture("data-connection-new-error", page.Markup);
    }

    [Theory]
    [InlineData(false, "input[placeholder='db-prod.honua.internal']")]
    [InlineData(true, "input[placeholder='db-prod.honua.internal']")]
    [InlineData(false, "input[type=password]")]
    [InlineData(true, "input[type=password]")]
    public async Task EditingConnectionSettingsDiscardsAnInFlightTestResult(bool enabled, string editedInput)
    {
        using var context = Context(enabled);
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        var operations = new Operations();
        context.Services.AddSingleton<IConsoleConnectionCreateOperation>(operations);
        var page = context.Render<OperateConnectionNewPage>();
        page.Find("input[placeholder='db-prod.honua.internal']").Input("original.example");
        page.Find("input[placeholder='honua_geo']").Input("spatial");
        page.Find("input[placeholder='honua_reader']").Input("reader");
        page.Find("input[type=password]").Input("fixture-password");
        var pending = page.FindAll("button").Single(b => b.TextContent.Trim() == "Test connection").ClickAsync(new());
        var registry = context.Services.GetRequiredService<ConsoleAgentContextRegistry>();
        Assert.Equal(enabled ? 1 : 0, registry.Current.Unsaved.PendingOperationCount);
        Assert.True(page.FindAll("button").Single(b => b.TextContent.Trim() == "Testing…").HasAttribute("disabled"));

        page.Find(editedInput).Input("changed-settings");
        await page.InvokeAsync(() => operations.Test.SetResult(ConsoleConnectionTestOutcome.MissingBinding("Obsolete test result")));
        await pending;

        Assert.DoesNotContain("Obsolete test result", page.Markup, StringComparison.Ordinal);
        Assert.Equal("changed-settings", page.Find(editedInput).GetAttribute("value"));
        Assert.Equal(0, registry.Current.Unsaved.PendingOperationCount);
        Assert.False(page.FindAll("button").Single(b => b.TextContent.Trim() == "Test connection").HasAttribute("disabled"));
    }

    [Fact]
    public async Task QueuedTestClickDoesNotStartASecondTest()
    {
        using var context = Context(true);
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        var operations = new Operations();
        context.Services.AddSingleton<IConsoleConnectionCreateOperation>(operations);
        var page = context.Render<OperateConnectionNewPage>();
        page.Find("input[placeholder='db-prod.honua.internal']").Input("original.example");
        page.Find("input[placeholder='honua_geo']").Input("spatial");
        page.Find("input[placeholder='honua_reader']").Input("reader");
        page.Find("input[type=password]").Input("fixture-password");
        var first = page.InvokeAsync(() => page.FindAll("button").Single(b => b.TextContent.Trim() == "Test connection").ClickAsync(new MouseEventArgs()));
        page.WaitForAssertion(() => Assert.Equal(1, operations.TestCalls));
        var second = page.InvokeAsync(() => page.FindAll("button").Single(b => b.TextContent.Contains("Test", StringComparison.Ordinal)).TriggerEventAsync("onclick", new MouseEventArgs()));
        operations.Test.SetResult(ConsoleConnectionTestOutcome.MissingBinding("Fixture"));
        await Task.WhenAll(first, second);
        Assert.Equal(1, operations.TestCalls);
    }

    [Fact]
    public async Task QueuedDetailTestDoesNotPersistASecondHealthCheck()
    {
        using var context = Context(true);
        var operations = new Operations();
        context.Services.AddSingleton<IConsoleConnectionCreateOperation>(operations);
        var page = context.Render<OperateConnectionDetailPage>(parameters => parameters.Add(component => component.ConnectionId, Connection.Id));
        var first = page.InvokeAsync(() => page.Find("button").ClickAsync(new MouseEventArgs()));
        page.WaitForAssertion(() => Assert.Single(operations.TestedConnections));
        var second = page.InvokeAsync(() => page.Find("button").TriggerEventAsync("onclick", new MouseEventArgs()));
        operations.Test.SetResult(ConsoleConnectionTestOutcome.MissingBinding("Fixture"));
        await Task.WhenAll(first, second);
        Assert.Single(operations.TestedConnections);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NavigationClearsThePreviousConnectionsTestOutcome(bool enabled)
    {
        using var context = Context(enabled);
        context.Services.AddSingleton<IOperateTransitionDataSource>(new Source { Connections = [Connection, SecondConnection] });
        var page = context.Render<OperateConnectionDetailPage>(p => p.Add(c => c.ConnectionId, Connection.Id));
        page.Find("button").Click();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("[role=status]")));

        page.Render(p => p.Add(c => c.ConnectionId, "second"));

        Assert.Equal("Second database", page.Find("h1").TextContent);
        Assert.Empty(page.FindAll("[role=status]"));
    }

    [Fact]
    public async Task PreviousConnectionsDelayedTestCannotReplaceCurrentTestOrClearItsBusyState()
    {
        using var context = Context(true);
        var operations = new Operations();
        context.Services.AddSingleton<IConsoleConnectionCreateOperation>(operations);
        context.Services.AddSingleton<IOperateTransitionDataSource>(new Source { Connections = [Connection, SecondConnection] });
        var page = context.Render<OperateConnectionDetailPage>(p => p.Add(c => c.ConnectionId, Connection.Id));
        var firstTest = page.Find("button").ClickAsync(new());
        page.Render(p => p.Add(c => c.ConnectionId, "second"));
        var secondTest = page.Find("button").ClickAsync(new());
        Assert.Equal(new[] { Connection.Id, "second" }, operations.TestedConnections);

        await page.InvokeAsync(() => operations.Test.SetResult(ConsoleConnectionTestOutcome.MissingBinding("Old connection result")));
        await firstTest;

        Assert.Equal("Second database", page.Find("h1").TextContent);
        Assert.DoesNotContain("Old connection result", page.Markup, StringComparison.Ordinal);
        Assert.True(page.Find("button").HasAttribute("disabled"));
        Assert.Equal(1, context.Services.GetRequiredService<ConsoleAgentContextRegistry>().Current.Unsaved.PendingOperationCount);
        await page.InvokeAsync(() => operations.SecondTest.SetResult(ConsoleConnectionTestOutcome.MissingBinding("Current connection result")));
        await secondTest;
        Assert.Contains("Current connection result", page.Markup, StringComparison.Ordinal);
        Assert.False(page.Find("button").HasAttribute("disabled"));
    }

    [Theory]
    [InlineData("connection a")]
    [InlineData("second")]
    public async Task OlderConnectionLoadCannotReplaceTheCurrentConnection(string currentId)
    {
        using var context = Context(true);
        var source = new Source { Load = new(TaskCreationOptions.RunContinuationsAsynchronously), Connections = [Connection, SecondConnection] };
        context.Services.AddSingleton<IOperateTransitionDataSource>(source);
        var page = context.Render<OperateConnectionDetailPage>(p => p.Add(c => c.ConnectionId, Connection.Id));
        page.Render(p => p.Add(c => c.ConnectionId, currentId));
        var renderCount = page.RenderCount;
        await page.InvokeAsync(() => source.Load.SetResult(new([Connection with { Name = "Outdated database" }], [], [], [], [])));
        page.WaitForState(() => page.RenderCount > renderCount);
        Assert.Equal(currentId == Connection.Id ? Connection.Name : "Second database", page.Find("h1").TextContent);
        Assert.Equal(0, context.Services.GetRequiredService<ConsoleAgentContextRegistry>().Current.Unsaved.PendingOperationCount);
    }

}
