using Bunit;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Microsoft.AspNetCore.Components.Web;

namespace Honua.Console.IntegrationTests;

public sealed partial class PublishWizardWorkspaceRenderTests
{
    public static TheoryData<string?> GenericGeometryTypes => ["GEOMETRY", "geometry", "Geometry", "GeometryZ", "GEOMETRYM", "Geometry ZM", "", null];

    [Theory]
    [MemberData(nameof(GenericGeometryTypes))]
    public async Task Wizard_PublishesAGenericGeometryColumnOnlyWithAChosenType(string? reportedType)
    {
        var publish = TableWithGeometry(reportedType);
        using var ctx = NewContext(StubOperateData.WithFixtures(), publish);
        var cut = ctx.Render<PublishWizardWorkspace>();
        await SelectServiceAndAdvanceAsync(cut);
        cut.Find("[data-connection-picker]").Change("conn-a");
        cut.Find("[data-table-picker]").Change("gis.parcels");

        Assert.True(cut.Find("button.publish-wizard-next").HasAttribute("disabled"));

        cut.Find("[data-publish-generic-geometry]").Change("MultiPolygon");
        await ContinueAsync(cut);
        Assert.Contains("MultiPolygon", cut.Find("[data-quick-step='review']").TextContent, StringComparison.Ordinal);
        await FinishAsync(cut);

        Assert.Equal("MultiPolygon", Assert.Single(publish.Commands).GeometryType);
    }

    [Fact]
    public async Task Wizard_AsksAgainForTheGeometryTypeOfAnotherTable()
    {
        using var ctx = NewContext(StubOperateData.WithFixtures(), TableWithGeometry("GEOMETRY"));
        var cut = ctx.Render<PublishWizardWorkspace>();
        await SelectServiceAndAdvanceAsync(cut);
        cut.Find("[data-connection-picker]").Change("conn-a");
        cut.Find("[data-table-picker]").Change("gis.parcels");
        cut.Find("[data-publish-generic-geometry]").Change("MultiPolygon");

        cut.Find("[data-table-picker]").Change("gis.wells");

        Assert.True(cut.Find("button.publish-wizard-next").HasAttribute("disabled"));
    }

    [Theory]
    [MemberData(nameof(GenericGeometryTypes))]
    public async Task QuickPublish_PublishesAGenericGeometryColumnOnlyWithAChosenType(string? reportedType)
    {
        var publish = TableWithGeometry(reportedType);
        using var ctx = NewContext(StubOperateData.WithFixtures(), publish);
        var cut = ctx.Render<OperatePublishLayerPage>();
        cut.Find("[data-workspace-field='connectionId']").Change("conn-a");
        cut.Find("[data-workspace-field='table']").Change("gis.parcels");

        await cut.Find("[data-workspace-publish]").ClickAsync(new MouseEventArgs());
        Assert.Empty(publish.Commands);
        Assert.Contains("geometry type", cut.Find("[data-publish-validation='blocking']").TextContent, StringComparison.Ordinal);

        cut.Find("[data-publish-generic-geometry]").Change("MultiPolygon");
        await cut.Find("[data-workspace-publish]").ClickAsync(new MouseEventArgs());

        Assert.Equal("MultiPolygon", Assert.Single(publish.Commands).GeometryType);
    }

    private static RecordingPublishOperation TableWithGeometry(string? geometryType) => new()
    {
        OnListTables = _ => Task.FromResult<IReadOnlyList<ServiceLayerPublishTable>>(
        [
            new() { Schema = "gis", Table = "parcels", GeometryColumn = "geom", GeometryType = geometryType, Srid = 4326 },
            new() { Schema = "gis", Table = "wells", GeometryColumn = "geom", GeometryType = geometryType, Srid = 4326 }
        ])
    };
}
