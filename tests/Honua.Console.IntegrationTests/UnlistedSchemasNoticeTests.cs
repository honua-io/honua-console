using Bunit;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed class UnlistedSchemasNoticeTests
{
    private const string Notice = "[data-unlisted-schemas]";
    private const string Reason = "Add a schema to the server setting to list its tables.";

    [Theory]
    [InlineData]
    [InlineData("roads")]
    public void TheConnectionPageNamesTheSchemasWhoseTablesAreNotListed(params string[] listedTables)
    {
        using var ctx = NewContext(new Listing(listedTables, ["gis", "water"]));

        var page = ctx.Render<OperateConnectionDetailPage>(p => p.Add(x => x.ConnectionId, "conn-a"));

        AssertNames(page, "gis", "water");
        Assert.Equal(listedTables.Length, page.FindAll("[data-connection-table-row]").Count);
    }

    [Fact]
    public void TheConnectionPageShowsNoNoticeWhenEverySchemaIsListed()
    {
        using var ctx = NewContext(new Listing([], []));

        var page = ctx.Render<OperateConnectionDetailPage>(p => p.Add(x => x.ConnectionId, "conn-a"));

        page.WaitForAssertion(() => Assert.Contains("No publishable tables", page.Markup, StringComparison.Ordinal));
        Assert.Empty(page.FindAll(Notice));
    }

    [Fact]
    public void TheDatasetsPageNamesThemWithTheirConnectionWhenNoTableIsUnpublished()
    {
        using var ctx = NewContext(new Listing([], ["gis"]));

        var page = ctx.Render<OperateDataPage>();

        AssertNames(page, "gis");
        Assert.Contains("for Parcels", page.Find(Notice).TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ThePublishWizardNamesThem()
    {
        using var ctx = NewContext(new Listing([], ["gis"]));
        var page = ctx.Render<PublishWizardWorkspace>();
        await PublishWizardWorkspaceRenderTests.SelectServiceAndAdvanceAsync(page);

        await page.Find("[data-connection-picker]").ChangeAsync(new ChangeEventArgs { Value = "conn-a" });

        AssertNames(page, "gis");
    }

    [Fact]
    public void TheQuickPublishFormNamesThem()
    {
        using var ctx = NewContext(new Listing([], ["gis"]));
        var page = ctx.Render<OperatePublishLayerPage>();
        Assert.Empty(page.FindAll(Notice));

        page.Find("[data-workspace-field='connectionId']").Change("conn-a");
        AssertNames(page, "gis");

        page.Find("[data-workspace-field='connectionId']").Change("");
        Assert.Empty(page.FindAll(Notice));
    }

    private static void AssertNames<T>(IRenderedComponent<T> page, params string[] schemas) where T : IComponent
    {
        page.WaitForAssertion(() => Assert.Equal(schemas, page.FindAll($"{Notice} code").Select(schema => schema.TextContent)));
        Assert.Contains(Reason, page.Find(Notice).TextContent, StringComparison.Ordinal);
    }

    private static BunitContext NewContext(IServiceLayerPublishOperation tables)
    {
        var ctx = new BunitContext();
        ctx.AddConsoleNotifications();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        ctx.Services.AddSingleton<IOperateTransitionDataSource>(new DatasetDataSource(
            connections: [new("conn-a", "Parcels", "postgis", "db/parcels", "reader", "Passed", "today", null)]));
        ctx.Services.AddSingleton<IConsoleConnectionCreateOperation>(new UnsupportedConsoleConnectionCreateOperation());
        ctx.Services.AddSingleton(tables);
        return ctx;
    }

    private sealed class Listing(string[] tables, string[] unlisted) : IServiceLayerPublishOperation
    {
        public Task<ServiceLayerTableList> ListTablesAsync(string connectionId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ServiceLayerTableList([.. tables.Select(table => new ServiceLayerPublishTable { Schema = "public", Table = table })])
            {
                UnlistedSchemas = unlisted,
                UnlistedSchemasReason = unlisted.Length == 0 ? null : Reason
            });

        public Task<ServiceLayerPublishResult> PublishAsync(ServiceLayerPublishCommand command, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
