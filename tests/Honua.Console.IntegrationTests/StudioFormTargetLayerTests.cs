using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

// The stored form's target is layer 7 of the service "inspections".
public sealed class StudioFormTargetLayerTests
{
    [Fact]
    public void LayerFields_AreThoseOfTheLayerAtTheTargetPosition()
    {
        var layers = Layers();
        using var ctx = CreateContext(layers);

        var page = OpenLayerFields(ctx);

        page.WaitForAssertion(() => Assert.Equal(["valve_status"], Columns(page)));
        Assert.Equal([42], layers.FieldReads);
    }

    [Fact]
    public async Task ALateAnswerForAnEarlierTarget_IsNotShown()
    {
        var answer = new TaskCompletionSource();
        var layers = Layers();
        layers.HeldFields = (42, answer.Task);
        using var ctx = CreateContext(layers);
        var page = OpenLayerFields(ctx);
        page.WaitForAssertion(() => Assert.Equal([42], layers.FieldReads));

        ChangeLayer(page, "0");
        page.WaitForAssertion(() => Assert.Equal(["hydrant_no"], Columns(page)));
        await page.InvokeAsync(answer.SetResult);
        page.Render();

        Assert.Equal(["hydrant_no"], Columns(page));
    }

    [Fact]
    public void ATargetThatIsNotInTheService_ListsNoFieldsAndSaysSo()
    {
        var layers = Layers();
        using var ctx = CreateContext(layers);
        var page = OpenLayerFields(ctx);
        page.WaitForAssertion(() => Assert.Equal(["valve_status"], Columns(page)));

        ChangeLayer(page, "41");

        page.WaitForAssertion(() => Assert.Equal("Layer 41 was not found in service inspections.", EmptyText(page)));
        Assert.Empty(Columns(page));
        Assert.Equal([42], layers.FieldReads);
    }

    [Fact]
    public void ATargetThatIsNotInTheLayersRead_NamesTheConnectionsThatCouldNotBeRead()
    {
        var layers = Layers();
        layers.RefuseLayers = true;
        using var ctx = CreateContext(layers);
        var page = OpenLayerFields(ctx);
        page.WaitForAssertion(() => Assert.Equal(["valve_status"], Columns(page)));

        ChangeLayer(page, "41");

        page.WaitForAssertion(() => Assert.Equal(
            "Layer 41 was not found in service inspections, and some connections could not be read.", EmptyText(page)));
    }

    [Fact]
    public void ATwicePublishedPosition_ListsNoFields()
    {
        var layers = Layers();
        layers.Publish((43, "inspections", 7), "pressure");
        using var ctx = CreateContext(layers);

        var page = OpenLayerFields(ctx);

        page.WaitForAssertion(() => Assert.Equal("More than one layer 7 was found in service inspections.", EmptyText(page)));
        Assert.Empty(layers.FieldReads);
    }

    [Fact]
    public void ALookupThatFails_ListsNoFieldsUntilItIsRepeated()
    {
        var layers = Layers();
        layers.RefuseConnections = true;
        using var ctx = CreateContext(layers);
        var page = OpenLayerFields(ctx);
        page.WaitForAssertion(() => Assert.StartsWith("The target layer could not be looked up. ", EmptyText(page), StringComparison.Ordinal));
        Assert.Empty(layers.FieldReads);

        layers.RefuseConnections = false;
        ChangeLayer(page, "0");

        page.WaitForAssertion(() => Assert.Equal(["hydrant_no"], Columns(page)));
    }

    [Theory]
    [InlineData("svc-streets", "road_name")]
    [InlineData("STREETS", "road_name")]
    [InlineData(" Inspections ", "hydrant_no")]
    public void AServiceNamedByItsIdOrInOtherLetterCase_IsFound(string typed, string field)
    {
        using var ctx = CreateContext(Layers());
        var page = OpenLayerFields(ctx);
        ChangeLayer(page, "0");

        ChangeService(page, typed);

        page.WaitForAssertion(() => Assert.Equal([field], Columns(page)));
    }

    [Fact]
    public void ANameThatIsAnotherServicesId_MeansTheServiceWithThatId()
    {
        var layers = Layers();
        layers.AddService("svc-lakes", "svc-streets");
        layers.Publish((9, "svc-streets", 0), "lake_name");
        using var ctx = CreateContext(layers);
        var page = OpenLayerFields(ctx);
        ChangeLayer(page, "0");

        ChangeService(page, "svc-streets");
        page.WaitForAssertion(() => Assert.Equal(["road_name"], Columns(page)));
        ChangeService(page, "SVC-STREETS");

        page.WaitForAssertion(() => Assert.Equal(["lake_name"], Columns(page)));
    }

    [Theory]
    [InlineData("rivers")]
    [InlineData("inspect")]
    [InlineData("SVC-inspections")]
    public void AnUnknownService_ListsNoFieldsAndSaysSo(string typed)
    {
        var layers = Layers();
        using var ctx = CreateContext(layers);
        var page = OpenLayerFields(ctx);
        page.WaitForAssertion(() => Assert.Equal(["valve_status"], Columns(page)));

        ChangeService(page, typed);

        page.WaitForAssertion(() => Assert.Equal($"No service with the id or name {typed} was found.", EmptyText(page)));
        Assert.Empty(Columns(page));
        Assert.Equal([42], layers.FieldReads);
    }

    [Fact]
    public void ServicesThatCannotBeListed_ListNoFieldsAndSaySo()
    {
        var layers = Layers();
        layers.RefuseServices = true;
        using var ctx = CreateContext(layers);

        var page = OpenLayerFields(ctx);

        page.WaitForAssertion(() => Assert.Equal(
            "The target service could not be looked up. Service navigation: Temporarily unavailable.", EmptyText(page)));
        Assert.Empty(layers.FieldReads);
    }

    [Fact]
    public void AServiceIdThatCannotBeChecked_ListsNoFields()
    {
        var layers = Layers();
        layers.RefuseContent = true;
        using var ctx = CreateContext(layers);

        var page = OpenLayerFields(ctx);

        page.WaitForAssertion(() => Assert.StartsWith("The target service could not be looked up. ", EmptyText(page), StringComparison.Ordinal));
        Assert.Empty(layers.FieldReads);
    }

    private static PublishedLayerServer Layers()
    {
        var layers = new PublishedLayerServer();
        layers.AddService("svc-inspections", "inspections");
        layers.AddService("svc-inspections-2024", "inspections_2024");
        layers.AddService("svc-streets", "streets");
        layers.Publish((41, "inspections", 0), "hydrant_no");
        layers.Publish((42, "inspections", 7), "valve_status");
        layers.Publish((7, "streets", 0), "road_name");
        return layers;
    }

    private static BunitContext CreateContext(PublishedLayerServer layers)
    {
        var forms = new DraftStoreServer();
        forms.Store("form-1", "Hydrants");
        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton<IStudioFormPackageDataSource>(new HonuaServerStudioFormPackageDataSource(forms.Forms()));
        ctx.Services.AddSingleton<IConsolePublicationNavigationSource>(new ServerConsolePublicationNavigationSource(layers));
        ctx.Services.AddSingleton<IHonuaConsoleContentClient>(layers.Content());
        ctx.Services.AddSingleton<IConsoleLayerFieldsOperation>(new HonuaServerConsoleLayerFieldsOperation(layers));
        return ctx;
    }

    private static IRenderedComponent<StudioFormBuilderPage> OpenLayerFields(BunitContext ctx)
    {
        var page = ctx.Render<StudioFormBuilderPage>();
        page.WaitForElement("button:contains('Hydrants')").Click();
        page.WaitForElement("[data-palette-tab='layer']").Click();
        return page;
    }

    private static void ChangeService(IRenderedComponent<StudioFormBuilderPage> page, string idOrName)
    {
        page.FindAll("button").First(button => button.TextContent.Trim() == "Configure").Click();
        page.WaitForElement("input[list='sfb-service-list']").Change(idOrName);
    }

    private static void ChangeLayer(IRenderedComponent<StudioFormBuilderPage> page, string position)
    {
        page.FindAll("button").First(button => button.TextContent.Trim() == "Configure").Click();
        page.WaitForElement(".console-input[type=number][min='0']").Change(position);
    }

    private static string[] Columns(IRenderedComponent<StudioFormBuilderPage> page) =>
        [.. page.FindAll("[data-layer-column]").Select(column => column.GetAttribute("data-layer-column") ?? "")];

    private static string EmptyText(IRenderedComponent<StudioFormBuilderPage> page) =>
        page.Find("[data-sfb-layer-empty] p").TextContent;
}
