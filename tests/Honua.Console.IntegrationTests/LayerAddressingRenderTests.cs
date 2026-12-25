using Bunit;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Honua.Console.TestSupport;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed class LayerAddressingRenderTests
{
    [Fact]
    public void EditingPolicySave_AddressesTheLayerByItsIndexInTheService()
    {
        var server = new LayerAddressingFixture();
        using var ctx = CreateContext(server);
        ctx.Services.AddSingleton<IConsoleLayerMetadataOperation>(new HonuaServerConsoleLayerMetadataOperation(server.CreateClient()));
        var page = ctx.Render<OperateLayerMetadataPage>(p => p.Add(x => x.ResourceId, LayerAddressingFixture.FirstLayerResourceId));
        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-editing-save]")));

        page.Find("[data-editing-delete]").Change("false");
        page.Find("[data-editing-save]").Click();

        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-editing-result]")));
        var put = Assert.Single(server.Requests, request => request.Method == HttpMethod.Put);
        Assert.Equal(
            $"/api/v1/admin/services/{LayerAddressingFixture.ServiceName}/layers/{LayerAddressingFixture.FirstServiceLayerIndex}/metadata",
            put.PathAndQuery);
    }

    [Fact]
    public void ExportLink_AddressesTheLayerByItsIndexInTheService()
    {
        var server = new LayerAddressingFixture();
        using var ctx = CreateContext(server);
        ctx.Services.AddSingleton<IConsoleLayerFieldsOperation>(new UnsupportedConsoleLayerFieldsOperation());

        var page = ctx.Render<OperateLayerDetailPage>(p => p.Add(x => x.ResourceId, LayerAddressingFixture.FirstLayerResourceId));

        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-layer-export-link]")));
        Assert.Equal(
            $"/console/operate/exports/new?serviceId={LayerAddressingFixture.ServiceName}&layerId={LayerAddressingFixture.FirstServiceLayerIndex}&name=Parcels",
            page.Find("[data-layer-export-link]").GetAttribute("href"));
    }

    private static BunitContext CreateContext(LayerAddressingFixture server)
    {
        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ = new NumberCheckInterop(ctx);
        ctx.AddConsoleNotifications();
        ctx.Services.AddSingleton<NavigationManager>(new MountedNavigationManager("/console/"));
        ctx.Services.AddSingleton<IOperateTransitionDataSource>(new HonuaServerOperateTransitionDataSource(server.CreateClient()));
        return ctx;
    }
}
