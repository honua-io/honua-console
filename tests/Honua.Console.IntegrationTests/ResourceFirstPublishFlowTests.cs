using System.Reflection;
using Bunit;
using Honua.Console.Shell;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Components.Operate;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;

namespace Honua.Console.IntegrationTests;

public sealed class ResourceFirstPublishFlowTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void QuickPublish_GenericGeometryRequiresExplicitTypeAndPassesTheChoice(bool enabled)
    {
        using var ctx = NewContext();
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = enabled });
        ctx.Services.AddSingleton<ConsoleAgentContextRegistry>();
        var publish = new RecordingPublishOperation("GEOMETRY");
        ctx.Services.AddSingleton<IServiceLayerPublishOperation>(publish);
        ctx.Services.AddSingleton<IOperateTransitionDataSource>(new OneConnectionDataSource("conn", "Source"));
        var page = ctx.Render<OperatePublishLayerPage>();
        page.Find("select[aria-label='Connection']").Change("conn");
        page.Find("select[aria-label='Table']").Change("public.parcels");
        page.Find("[data-workspace-field='serviceName']").Input("parcels-fs");
        page.Find("[data-workspace-field='layerName']").Input("Parcels");
        page.Find("[data-workspace-publish]").Click();
        Assert.Equal(0, publish.PublishCalls);
        Assert.Contains("Select the geometry type", page.Markup, StringComparison.Ordinal);
        page.Find("select[aria-label='Geometry type']").Change("Polygon");
        page.Find("[data-workspace-publish]").Click();
        Assert.Equal(1, publish.PublishCalls);
        Assert.Equal("Polygon", publish.LastCommand?.GeometryType);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void QuickPublish_ConcreteGeometryNeedsNoOverride(bool enabled)
    {
        using var ctx = NewContext();
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = enabled });
        ctx.Services.AddSingleton<ConsoleAgentContextRegistry>();
        var publish = new RecordingPublishOperation("Point");
        ctx.Services.AddSingleton<IServiceLayerPublishOperation>(publish);
        ctx.Services.AddSingleton<IOperateTransitionDataSource>(new OneConnectionDataSource("conn", "Source"));
        var page = ctx.Render<OperatePublishLayerPage>();
        page.Find("select[aria-label='Connection']").Change("conn");
        page.Find("select[aria-label='Table']").Change("public.parcels");
        Assert.Empty(page.FindAll("select[aria-label='Geometry type']"));
        page.Find("[data-workspace-field='serviceName']").Input("points-fs");
        page.Find("[data-workspace-field='layerName']").Input("Points");
        if (enabled)
        {
            var state = ctx.Services.GetRequiredService<ConsoleAgentContextRegistry>().Current;
            Assert.Equal("/operate/publishing/quick", state.Route);
            Assert.Equal(4, state.Unsaved.ChangedFieldCount);
            page.Find("[data-service-public-name]").Change("public-points");
            Assert.Equal(5, ctx.Services.GetRequiredService<ConsoleAgentContextRegistry>().Current.Unsaved.ChangedFieldCount);
            page.Find("[data-service-public-name]").Change("");
            Assert.Equal(4, ctx.Services.GetRequiredService<ConsoleAgentContextRegistry>().Current.Unsaved.ChangedFieldCount);
            Assert.Empty(state.Entities);
            CatalogAdminPreview.Capture("data-quick-publish", page.Markup);
        }
        page.Find("[data-workspace-publish]").Click();
        Assert.Equal("Point", publish.LastCommand?.GeometryType);
        if (enabled)
        {
            Assert.Equal(0, ctx.Services.GetRequiredService<ConsoleAgentContextRegistry>().Current.Unsaved.ChangedFieldCount);
            CatalogAdminPreview.Capture("data-quick-publish-complete", page.Markup);
        }
    }

    private static void AssertStepHeading(IRenderedComponent<DataToPublishFlow> cut, string step, string? heading)
    {
        var body = cut.Find($"[data-step-body='{step}']");
        var headings = body.QuerySelectorAll("h2");
        if (heading is null)
        {
            Assert.Empty(headings);
            return;
        }

        Assert.Equal(heading, Assert.Single(headings).TextContent.Trim());
        Assert.Equal(body.TagName == "DIV", body.QuerySelector("section.console-panel[aria-labelledby]") is not null);
        if (body.TagName == "DIV") Assert.Empty(body.QuerySelectorAll(".console-kicker"));
    }

    private static BunitContext NewContext()
    {
        var ctx = new BunitContext();
        ctx.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        ctx.AddConsoleNotifications();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        return ctx;
    }

    private static void RegisterMissingBinding(BunitContext ctx)
    {
        ctx.Services.AddSingleton<IConsoleFileImportOperation>(new UnsupportedConsoleFileImportOperation());
        ctx.Services.AddSingleton<IServiceLayerPublishOperation>(new UnsupportedServiceLayerPublishOperation());
        ctx.Services.AddSingleton<IOperateTransitionDataSource>(new UnsupportedOperateTransitionDataSource());
        ctx.Services.AddSingleton<IServiceConfigurationOperation>(new UnsupportedServiceConfigurationOperation());
        ctx.Services.AddSingleton<IStudioMapStyleCatalogDataSource>(new UnsupportedStudioMapStyleCatalogDataSource());
    }

    [Fact]
    public void AddDataPage_WithLegacyAiQuery_RendersNoAiDriverEntryPoint()
    {
        using var ctx = NewContext();
        RegisterMissingBinding(ctx);
        ctx.Services.GetRequiredService<Bunit.TestDoubles.BunitNavigationManager>()
            .NavigateTo("/operate/data/new?source=ai&driver=ai");

        var cut = ctx.Render<OperateDataFlowPage>();

        Assert.Empty(cut.FindAll("[data-driver], [data-ai-driver], [data-intake-mode='Ai'], textarea"));
        Assert.Single(cut.FindAll("[data-workspace-open]"));
        Assert.Single(cut.FindAll("[data-step-body='AddData']"));
    }

    [Fact]
    public void ResourceReadFailure_ShowsOneRecoveryNoticeAndNeverAnEmptyTree()
    {
        using var ctx = NewContext();
        RegisterMissingBinding(ctx);
        var cut = ctx.Render<OperateDataPage>();
        cut.WaitForAssertion(() =>
        {
            Assert.Single(cut.FindAll("[data-connection-notice]"));
            Assert.Empty(cut.FindAll("[data-tree-empty], [data-resource-tree]"));
            Assert.Contains("Connect environment", cut.Markup, StringComparison.Ordinal);
        });
    }

    // ----------------------------------------------------------------- mapping authority

    [Fact]
    public void PlanPublications_MapsEachEnabledProtocolToAPublicationWithRoute()
    {
        var plans = PublishProtocolCatalog.PlanPublications(
            "city/parcels",
            ["Stac", "FeatureServer"]); // deliberately out of catalog order

        // One publication per enabled protocol, in stable catalog order (FeatureServer before Stac).
        Assert.Equal(2, plans.Count);
        Assert.Equal("FeatureServer", plans[0].ProtocolId);
        Assert.Equal("esri-feature-service", plans[0].ServiceType);
        Assert.Equal("/rest/services/city%2Fparcels/FeatureServer", plans[0].Route);
        Assert.Equal("Stac", plans[1].ProtocolId);
        Assert.Equal("/stac", plans[1].Route);
    }

    [Fact]
    public void PlanPublications_KeepsUncataloguedProtocols_WithOnlyTheirKnownRoutes()
    {
        var plans = PublishProtocolCatalog.PlanPublications("svc", ["NotAProtocol", "VectorTileServer", "FeatureServer"]);

        Assert.Equal(["FeatureServer", "NotAProtocol", "VectorTileServer"], plans.Select(plan => plan.ProtocolId));
        Assert.Equal("NotAProtocol", plans[1].Label);
        Assert.Null(plans[1].Route);
        Assert.Equal("/rest/services/svc/VectorTileServer", plans[2].Route);
    }

    [Theory]
    [InlineData("FeatureServer", "esri-feature-service")]
    [InlineData("MapServer", "esri-map-service")]
    [InlineData("Stac", "stac-api")]
    [InlineData("Wfs20", "wfs")]
    [InlineData("OgcFeatures", "ogc-api-features")]
    public void Find_ResolvesProtocolToItsMetadataV2ServiceType(string protocolId, string serviceType)
    {
        var descriptor = PublishProtocolCatalog.Find(protocolId);
        Assert.NotNull(descriptor);
        Assert.Equal(serviceType, descriptor!.ServiceType);
    }

    [Theory]
    // metadata-v2 service-type strings.
    [InlineData("esri-feature-service", new[] { "FeatureServer" })]
    [InlineData("stac-api", new[] { "Stac" })]
    // single ServiceProtocols ids.
    [InlineData("FeatureServer", new[] { "FeatureServer" })]
    // honua-server joins enabled protocols → catalog-ordered protocol set, never fabricated.
    [InlineData("FeatureServer, MapServer", new[] { "FeatureServer", "MapServer" })]
    [InlineData("MapServer, FeatureServer", new[] { "FeatureServer", "MapServer" })]
    // display names the in-memory/demo source uses.
    [InlineData("Feature service", new[] { "FeatureServer" })]
    // the "Geo service" fallback maps to nothing (no protocol claimed).
    [InlineData("Geo service", new string[0])]
    public void ResolveServiceTypeProtocols_MapsDisplayAndProtocolValuesToProtocolIds(string serviceType, string[] expected)
    {
        var ids = PublishProtocolCatalog.ResolveServiceTypeProtocols(serviceType)
            .Select(d => d.Id)
            .ToArray();

        Assert.Equal(expected, ids);
    }

    [Theory]
    [InlineData("Survey", "/rest/services/Survey/Public%20parcels/FeatureServer")]
    [InlineData(null, null)]
    public void TreeBuilder_UsesThePublicPathAndNeverInventsRootForAnUnresolvedFolder(string? folderName, string? expectedRoute)
    {
        var service = Service("logical-id", "FeatureServer", Layer(1, "rsc_parcels")) with
        {
            FolderId = "folder",
            FolderName = folderName,
            PublicName = "Public parcels"
        };
        var tree = ResourcePublicationsTreeBuilder.Build([EditPreview("rsc_parcels", "Parcels")], [service]);
        Assert.Equal(expectedRoute, Assert.Single(Assert.Single(tree).Publications).Route);
    }

    [Fact]
    public void TreeBuilder_WithJoinedProtocolServiceType_ShowsResourceRunningWithPublications()
    {
        // Regression: existing server data populates ServiceType as joined protocol names ("FeatureServer,
        // MapServer"), not the metadata-v2 strings — the tree must still mark the resource Running with its
        // protocol publications rather than falling through to Draft.
        IReadOnlyList<OperateResourceEditPreview> resources = [EditPreview("rsc_parcels", "parcels")];
        IReadOnlyList<OperateServiceDetail> services =
        [
            Service("city/parcels", "FeatureServer, MapServer", Layer(1, "rsc_parcels")),
        ];

        var nodes = ResourcePublicationsTreeBuilder.Build(resources, services);

        var parcels = nodes.Single(node => node.ResourceId == "rsc_parcels");
        Assert.Equal("Running", parcels.Status);
        Assert.Equal(new[] { "FeatureServer", "MapServer" }, parcels.Publications.Select(p => p.ProtocolId).ToArray());
        Assert.Equal("/rest/services/city%2Fparcels/FeatureServer", parcels.Publications[0].Route);
        Assert.Equal("/rest/services/city%2Fparcels/MapServer", parcels.Publications[1].Route);
    }

    // ----------------------------------------------------------------- tree builder

    [Fact]
    public void TreeBuilder_GroupsServicePublicationsUnderTheirCanonicalResource()
    {
        IReadOnlyList<OperateResourceEditPreview> resources =
        [
            EditPreview("rsc_parcels", "parcels"),
            EditPreview("rsc_zoning", "zoning"),
        ];
        IReadOnlyList<OperateServiceDetail> services =
        [
            Service("city/parcels", "esri-feature-service", Layer(1, "rsc_parcels")),
            Service("stac/parcels", "stac-api", Layer(2, "rsc_parcels")),
        ];

        var nodes = ResourcePublicationsTreeBuilder.Build(resources, services);

        var parcels = nodes.Single(node => node.ResourceId == "rsc_parcels");
        Assert.Equal("Running", parcels.Status);
        Assert.Equal(new[] { "FeatureServer", "Stac" }, parcels.Publications.Select(p => p.ProtocolId).ToArray());
        Assert.Equal("/rest/services/city%2Fparcels/FeatureServer", parcels.Publications[0].Route);

        // A resource with no published service layer is a draft node with no publications (not fabricated).
        var zoning = nodes.Single(node => node.ResourceId == "rsc_zoning");
        Assert.Equal("Draft", zoning.Status);
        Assert.Empty(zoning.Publications);
    }

    [Fact]
    public void Tree_RendersResourceNodesAndDraftPublishAffordance()
    {
        using var ctx = NewContext();
        IReadOnlyList<ResourceTreeNode> nodes =
        [
            new("rsc_parcels", "parcels", "file", "Running", 0, null,
                [new("FeatureServer", "FeatureServer", true, "/city/parcels/FeatureServer/0")]),
            new("rsc_zoning", "zoning", "table", "Draft", 0, null, []),
        ];

        var cut = ctx.Render<ResourcePublicationsTree>(p => p.Add(c => c.Nodes, nodes));

        Assert.Contains("data-resource-node=\"rsc_parcels\"", cut.Markup, StringComparison.Ordinal);
        Assert.Contains("data-resource-node=\"rsc_zoning\"", cut.Markup, StringComparison.Ordinal);
        // The draft resource exposes a Publish → affordance into the flow.
        Assert.Contains("source=existingresource", cut.Markup, StringComparison.Ordinal);
    }

    // ----------------------------------------------------------------- protocol picker

    [Fact]
    public void Picker_RendersEnabledProtocolsAndPublicationPreview()
    {
        using var ctx = NewContext();

        var cut = ctx.Render<PublishProtocolPicker>(p => p
            .Add(c => c.Enabled, new[] { "FeatureServer", "MapServer", "Stac" })
            .Add(c => c.ServiceName, "city/parcels"));

        Assert.Contains("data-publication-preview", cut.Markup, StringComparison.Ordinal);
        Assert.Contains("Will serve through: FeatureServer · MapServer · STAC API", cut.Markup, StringComparison.Ordinal);
        Assert.Contains("data-protocol=\"FeatureServer\"", cut.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void Picker_TogglingAProtocol_RaisesTheNewEnabledSetInCatalogOrder()
    {
        using var ctx = NewContext();
        IReadOnlyCollection<string>? raised = null;

        var cut = ctx.Render<PublishProtocolPicker>(p => p
            .Add(c => c.Enabled, new[] { "FeatureServer" })
            .Add(c => c.EnabledChanged, set => raised = set));

        // Enable WMS — the raised set must be ordered by the catalog (FeatureServer before Wms).
        cut.Find("input[data-protocol=\"Wms\"]").Change(true);

        Assert.NotNull(raised);
        Assert.Equal(new[] { "FeatureServer", "Wms" }, raised!.ToArray());
    }

    [Fact]
    public void Picker_TogglingAProtocol_KeepsTheProtocolsTheCatalogLacks()
    {
        using var ctx = NewContext();
        IReadOnlyCollection<string>? raised = null;

        var cut = ctx.Render<PublishProtocolPicker>(p => p
            .Add(c => c.Enabled, new[] { "FeatureServer", "Grpc", "FutureProtocol" })
            .Add(c => c.EnabledChanged, set => raised = set));

        cut.Find("input[data-protocol='Wms']").Change(true);

        Assert.Equal(["FeatureServer", "Wms", "FutureProtocol", "Grpc"], raised);
    }

    [Fact]
    public void Picker_AnUncataloguedProtocolTurnedOff_CanBeTurnedBackOn()
    {
        using var ctx = NewContext();
        IReadOnlyCollection<string>? raised = null;

        var cut = ctx.Render<PublishProtocolPicker>(p => p
            .Add(c => c.Enabled, new[] { "FeatureServer" })
            .Add(c => c.Current, new[] { "FeatureServer", "Grpc" })
            .Add(c => c.EnabledChanged, set => raised = set));

        var grpc = cut.Find("[data-protocol-group='other'] input[data-protocol='Grpc']");
        Assert.False(grpc.HasAttribute("checked"));
        grpc.Change(true);

        Assert.Equal(["FeatureServer", "Grpc"], raised);
    }

    // ----------------------------------------------------------------- flow host

    [Fact]
    public void Flow_RendersStepRailAndAddDataStep()
    {
        using var ctx = NewContext();
        RegisterMissingBinding(ctx);

        var cut = ctx.Render<DataToPublishFlow>();

        Assert.Contains("data-step-rail", cut.Markup, StringComparison.Ordinal);
        Assert.Contains("data-step=\"AddData\"", cut.Markup, StringComparison.Ordinal);
        Assert.Contains("data-step=\"Publish\"", cut.Markup, StringComparison.Ordinal);
        Assert.Contains("data-step-body=\"AddData\"", cut.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void Flow_ExistingResourceSource_SkipsIngestAndLandsOnPublish()
    {
        using var ctx = NewContext();
        RegisterExistingResource(ctx);
        BindSettings(ctx, ParcelsSettings);

        var cut = ctx.Render<DataToPublishFlow>(p => p.Add(c => c.InitialSource, "existingresource"));

        // Choose the existing resource, then continue — the flow must skip ② Resource and land on ③ Publish.
        cut.Find("select[aria-label=\"Existing dataset\"]").Change("rsc_parcels");
        cut.Find("[data-step-body=\"AddData\"] button.console-button").Click();

        Assert.Contains("data-step-body=\"Publish\"", cut.Markup, StringComparison.Ordinal);
        Assert.Contains("data-publish-protocol-picker", cut.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void Flow_ContinueWhileTheServiceSettingsAreLoading_CannotBeClickedAgain()
    {
        using var ctx = NewContext();
        RegisterExistingResource(ctx);
        var settingsRead = new TaskCompletionSource();
        ctx.Services.AddSingleton<IServiceConfigurationOperation>(
            new RecordingServiceConfiguration(ParcelsSettings) { SettingsGate = settingsRead.Task });

        var cut = ctx.Render<DataToPublishFlow>(p => p.Add(c => c.InitialSource, "existingresource"));
        cut.Find("select[aria-label=\"Existing dataset\"]").Change("rsc_parcels");
        cut.Find("[data-step-body=\"AddData\"] button.console-button").Click();

        Assert.True(cut.Find("[data-step-body=\"AddData\"] button.console-button").HasAttribute("disabled"));

        settingsRead.SetResult();

        cut.WaitForAssertion(() => Assert.Contains("data-step-body=\"Publish\"", cut.Markup, StringComparison.Ordinal));
    }

    [Fact]
    public void Flow_ExistingResource_StartsFromItsCurrentServiceAndProtocols()
    {
        using var ctx = NewContext();
        RegisterExistingResource(ctx);
        BindSettings(ctx, ParcelsSettings);

        var cut = ctx.Render<DataToPublishFlow>(p => p.Add(c => c.InitialSource, "existingresource"));
        cut.Find("select[aria-label=\"Existing dataset\"]").Change("rsc_parcels");
        cut.Find("[data-step-body=\"AddData\"] button.console-button").Click();

        Assert.Equal("parcels", cut.Find("[data-service-slot]").TextContent);
        Assert.True(cut.Find("[data-protocol='FeatureServer']").HasAttribute("checked"));
        Assert.True(cut.Find("[data-protocol='MapServer']").HasAttribute("checked"));
        Assert.False(cut.Find("[data-protocol='Stac']").HasAttribute("checked"));
        Assert.Single(cut.FindAll("[data-service-fixed]"));
    }

    [Fact]
    public void Flow_ExistingResourceReachesGoLiveWithTheRealApply()
    {
        using var ctx = NewContext();
        var cut = RenderExistingResourceFlow(ctx, new ConsoleV4Options { Enabled = false });
        Assert.Equal("Add data & publish", cut.Find("h1").TextContent);
        AssertStepHeading(cut, "AddData", null);
        ContinueFrom(cut, "AddData");
        AssertStepHeading(cut, "Publish", "Choose how to expose this dataset");
        ContinueFrom(cut, "Publish");
        AssertStepHeading(cut, "Style", "Style this dataset");
        ContinueFrom(cut, "Style");
        AssertStepHeading(cut, "GoLive", "parcels → parcels");
        Assert.Empty(cut.FindAll("[data-step-body='GoLive'] [role='region']"));

        cut.Find("[data-go-live-apply]").Click();
        Assert.Empty(cut.FindAll("[data-step-body='GoLive'] [role='region']"));
        AssertRealApplyResults(cut);
    }

    [Fact]
    public void Flow_V4ExistingResourceReachesGoLiveWithTheRealApply()
    {
        using var ctx = NewContext();
        var cut = RenderExistingResourceFlow(ctx, new ConsoleV4Options { Enabled = true });
        Assert.Equal("Add data", cut.Find("h1").TextContent);
        AssertStepHeading(cut, "AddData", "Choose data");
        CatalogAdminPreview.Capture("data-flow-add", cut.Markup);
        ContinueFrom(cut, "AddData");
        AssertStepHeading(cut, "Publish", "Publish parcels");
        CatalogAdminPreview.Capture("data-flow-publish", cut.Markup);
        ContinueFrom(cut, "Publish");
        AssertStepHeading(cut, "Style", "Style this dataset");
        ContinueFrom(cut, "Style");
        AssertStepHeading(cut, "GoLive", "Go live: parcels → parcels");
        Assert.Single(cut.FindAll("[data-step-body='GoLive'] [role='region']"));

        cut.Find("[data-go-live-apply]").Click();
        Assert.Single(cut.FindAll("[data-step-body='GoLive'] [role='region']"));
        CatalogAdminPreview.Capture("data-flow-golive", cut.Markup);
        AssertRealApplyResults(cut);
    }

    private static IRenderedComponent<DataToPublishFlow> RenderExistingResourceFlow(BunitContext ctx, ConsoleV4Options v4Options)
    {
        RegisterExistingResource(ctx);
        ctx.Services.AddSingleton(v4Options);
        BindSettings(ctx, ParcelsSettings);
        var cut = ctx.Render<DataToPublishFlow>(p => p.Add(c => c.InitialSource, "existingresource"));
        cut.Find("select[aria-label=\"Existing dataset\"]").Change("rsc_parcels");
        return cut;
    }

    private static void ContinueFrom(IRenderedComponent<DataToPublishFlow> cut, string step) =>
        cut.Find($"[data-step-body=\"{step}\"] button.console-button:not(.console-button-secondary)").Click();

    private static void AssertRealApplyResults(IRenderedComponent<DataToPublishFlow> cut)
    {
        Assert.Equal(2, cut.FindAll("[data-protocol-result]").Count);
        Assert.DoesNotContain("publishes table sources directly", cut.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("Unsupported here", cut.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void Flow_StyleLinkWithoutEdits_KeepsTheServiceAccess()
    {
        using var ctx = NewContext();
        var services = BindSettings(ctx, ParcelsSettings with { HasAccessPolicy = true, AllowedRoles = ["police"] });

        var cut = ApplyFromStyleLink(ctx);

        Assert.Null(services.LastAccessPolicy);
        Assert.Contains("only these roles: police", cut.Find("[data-current-access]").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Flow_ForbiddenServiceSettingsRead_ShowsThePermissionState()
    {
        using var ctx = NewContext();
        RegisterExistingResource(ctx);
        BindSettings(ctx, ServiceSettingsView.Unreadable(
            "parcels",
            new OperateCapabilityState("Services", "Missing permission", "service-settings", "Forbidden by honua-server.")));

        var cut = ctx.Render<DataToPublishFlow>(p => p
            .Add(c => c.InitialResource, "rsc_parcels")
            .Add(c => c.InitialStep, "style"));

        Assert.Single(cut.FindAll("[data-step-body='AddData']"));
        Assert.Empty(cut.FindAll("[data-flow-missing-binding]"));
        Assert.Contains("Missing permission", cut.Markup, StringComparison.Ordinal);
        Assert.Contains("Forbidden by honua-server.", cut.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void Flow_UnboundServiceSettings_ShowsTheMissingBinding()
    {
        using var ctx = NewContext();
        RegisterExistingResource(ctx);
        BindSettings(ctx, ServiceSettingsView.Unbound("parcels", "No Honua server is configured."));

        var cut = ctx.Render<DataToPublishFlow>(p => p
            .Add(c => c.InitialResource, "rsc_parcels")
            .Add(c => c.InitialStep, "style"));

        Assert.Single(cut.FindAll("[data-step-body='AddData']"));
        Assert.Contains("No Honua server is configured.", cut.Find("[data-flow-missing-binding]").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Flow_StyleLinkWithoutEdits_KeepsEveryEnabledProtocol()
    {
        using var ctx = NewContext();
        var services = BindSettings(ctx, ParcelsSettings with { EnabledProtocols = ServerDefaultProtocols });

        var cut = ApplyFromStyleLink(ctx);

        Assert.Equal(ServerDefaultProtocols, services.Settings.EnabledProtocols);
        Assert.Null(services.LastProtocols);
        Assert.Equal(ServerDefaultProtocols.Length, cut.FindAll("[data-protocol-result][data-state='succeeded']").Count);
        Assert.Single(cut.FindAll("[data-go-live-done]"));
    }

    [Fact]
    public void Flow_ServiceWithOnlyAnUncataloguedProtocol_StartsWithThatProtocolAlone()
    {
        using var ctx = NewContext();
        RegisterExistingResource(ctx);
        BindSettings(ctx, ParcelsSettings with { EnabledProtocols = ["Grpc"] });

        var cut = ctx.Render<DataToPublishFlow>(p => p
            .Add(c => c.InitialResource, "rsc_parcels")
            .Add(c => c.InitialStep, "publish"));

        Assert.Equal("Grpc", Assert.Single(cut.FindAll("[data-protocol][checked]")).GetAttribute("data-protocol"));
    }

    private static readonly string[] ServerDefaultProtocols =
    [
        "FeatureServer", "MapServer", "VectorTileServer", "OgcFeatures", "OGC-API-Maps", "OGC-API-Tiles",
        "Wms", "Wfs20", "Wmts", "OData", "Stac", "Grpc",
    ];

    private static ServiceSettingsView ParcelsSettings { get; } =
        new() { Bound = true, ServiceName = "parcels", EnabledProtocols = ["FeatureServer", "MapServer"] };

    private static RecordingServiceConfiguration BindSettings(BunitContext ctx, ServiceSettingsView settings)
    {
        var services = new RecordingServiceConfiguration(settings);
        ctx.Services.AddSingleton<IServiceConfigurationOperation>(services);
        return services;
    }

    private static IRenderedComponent<DataToPublishFlow> ApplyFromStyleLink(BunitContext ctx)
    {
        RegisterExistingResource(ctx);
        var cut = ctx.Render<DataToPublishFlow>(p => p
            .Add(c => c.InitialResource, "rsc_parcels")
            .Add(c => c.InitialStep, "style"));
        ContinueFrom(cut, "Style");
        cut.Find("[data-go-live-apply]").Click();
        return cut;
    }

    [Fact]
    public void Flow_FileSource_LinksToTheSupportedImportInsteadOfAnInlineUpload()
    {
        using var ctx = NewContext();
        RegisterMissingBinding(ctx);

        var cut = ctx.Render<DataToPublishFlow>(p => p.Add(c => c.InitialSource, "file"));

        Assert.Single(cut.FindAll("a[href='/operate/resources/import?from=add-data']"));
        Assert.Empty(cut.FindAll("input[type='file']"));
        Assert.Empty(cut.FindAll("[data-step-body='AddData'] button.console-button"));
    }

    // ----------------------------------------------------------------- redirects

    [Theory]
    [InlineData("operate/resources", "/operate/data")]
    [InlineData("operate/resources/new", "/operate/data/new")]
    [InlineData("operate/alerts", "/operate/observability#alerts")]
    public void Redirects_FoldOldListAliasesIntoTheUnifiedFlow(string from, string expectedTarget)
    {
        using var ctx = NewContext();
        var nav = ctx.Services.GetRequiredService<Bunit.TestDoubles.BunitNavigationManager>();
        nav.NavigateTo(from);

        ctx.Render<OperateDataRedirects>();

        Assert.EndsWith(expectedTarget, nav.Uri, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/operate/resources/import", "OperateImportFilePage")]
    [InlineData("/operate/publishing/quick", "OperatePublishLayerPage")]
    [InlineData("/operate/import/service", "OperateImportServicePage")]
    [InlineData("/operate/layers", "OperateLayersPage")]
    [InlineData("/operate/services", "OperateServicesPage")]
    public void OldEntryPoints_WithADedicatedPage_AreOwnedByThatPage(string route, string expectedOwner)
    {
        var owners =
            (from type in typeof(ConsoleRoutes).Assembly.GetTypes()
             where typeof(IComponent).IsAssignableFrom(type)
             from attribute in type.GetCustomAttributes<RouteAttribute>(inherit: false)
             where string.Equals(attribute.Template, route, StringComparison.Ordinal)
             select type.Name)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal([expectedOwner], owners);
    }

    [Fact]
    public void Flow_RemoteServiceSource_EmbedsTheImportSurface_NotADeadEnd()
    {
        using var ctx = NewContext();
        // Remote-service import must be reachable through the unified flow (the old /operate/import/service
        // route redirects to source=remoteservice): the AddData step embeds the import surface rather than
        // dead-ending with "use the dedicated import surface".
        ctx.Services.AddSingleton<IConsoleFileImportOperation>(new UnsupportedConsoleFileImportOperation());
        ctx.Services.AddSingleton<IServiceLayerPublishOperation>(new UnsupportedServiceLayerPublishOperation());
        ctx.Services.AddSingleton<IOperateTransitionDataSource>(new UnsupportedOperateTransitionDataSource());
        ctx.Services.AddSingleton<IServiceConfigurationOperation>(new UnsupportedServiceConfigurationOperation());
        ctx.Services.AddSingleton<IStudioMapStyleCatalogDataSource>(new UnsupportedStudioMapStyleCatalogDataSource());
        ctx.Services.AddSingleton<IConsoleServiceImportOperation>(new UnsupportedConsoleServiceImportOperation());

        var cut = ctx.Render<DataToPublishFlow>(p => p.Add(c => c.InitialSource, "remoteservice"));

        Assert.Contains("data-remote-service-import", cut.Markup, StringComparison.Ordinal);
        // The embedded import surface (OperateImportServicePage) renders its discovery form.
        Assert.Contains("Import from a service", cut.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("use the dedicated import surface", cut.Markup, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("dedicated import surface", cut.Markup, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Flow_ChoosingATableConnection_HandsOffToQuickPublish()
    {
        using var ctx = NewContext();
        ctx.Services.AddSingleton<IConsoleFileImportOperation>(new UnsupportedConsoleFileImportOperation());
        ctx.Services.AddSingleton<IOperateTransitionDataSource>(new OneConnectionDataSource("conn1", "Primary"));
        ctx.Services.AddSingleton<IServiceConfigurationOperation>(new UnsupportedServiceConfigurationOperation());
        ctx.Services.AddSingleton<IStudioMapStyleCatalogDataSource>(new UnsupportedStudioMapStyleCatalogDataSource());
        var nav = ctx.Services.GetRequiredService<Bunit.TestDoubles.BunitNavigationManager>();

        var cut = ctx.Render<DataToPublishFlow>(p => p.Add(c => c.InitialSource, "table"));
        cut.Find("select[aria-label=\"Connection\"]").Change("conn1");

        Assert.EndsWith("/operate/publishing/quick?from=add-data", nav.Uri, StringComparison.Ordinal);
    }

    // ----------------------------------------------------------------- helpers

    private static void RegisterExistingResource(BunitContext ctx)
    {
        ctx.Services.AddSingleton<IConsoleFileImportOperation>(new UnsupportedConsoleFileImportOperation());
        ctx.Services.AddSingleton<IStudioMapStyleCatalogDataSource>(new UnsupportedStudioMapStyleCatalogDataSource());
        ctx.Services.AddSingleton<IOperateTransitionDataSource>(new OneResourceDataSource("rsc_parcels", "parcels"));
    }

    private static OperateResourceEditPreview EditPreview(string id, string name) =>
        new(id, name, "file", "—", "Valid",
            new OperateBlastRadius([], [], [], [], [], []), [], []);

    private static OperateServiceLayer Layer(int layerId, string canonicalResourceId) =>
        new(layerId, $"layer{layerId}", "Polygon", canonicalResourceId, canonicalResourceId);

    private static OperateServiceDetail Service(string name, string serviceType, params OperateServiceLayer[] layers) =>
        new(name, name, serviceType, "Running", "managed", layers, [], []);

    private sealed class OneConnectionDataSource(string connectionId, string name) : IOperateTransitionDataSource
    {
        private readonly OperateConnectionSummary _connection =
            new(connectionId, name, "PostGIS", "db", "principal", "Connected", "now", null);

        public Task<OperateTransitionWorkspace> GetWorkspaceAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new OperateTransitionWorkspace([_connection], [], [], [], []));

        public Task<OperateConnectionSummary?> FindConnectionAsync(string connectionId, CancellationToken cancellationToken = default) =>
            Task.FromResult<OperateConnectionSummary?>(_connection);

        public Task<OperateResourceEditPreview?> FindResourceEditAsync(string resourceId, CancellationToken cancellationToken = default) =>
            Task.FromResult<OperateResourceEditPreview?>(null);

        public Task<OperateServiceDetail?> FindServiceAsync(string serviceName, CancellationToken cancellationToken = default) =>
            Task.FromResult<OperateServiceDetail?>(null);
    }

    private sealed class RecordingPublishOperation(string geometryType) : IServiceLayerPublishOperation
    {
        public int PublishCalls { get; private set; }
        public ServiceLayerPublishCommand? LastCommand { get; private set; }

        public Task<ServiceLayerPublishResult> PublishAsync(
            ServiceLayerPublishCommand command, CancellationToken cancellationToken = default)
        {
            PublishCalls++;
            LastCommand = command;
            return Task.FromResult(new ServiceLayerPublishResult
            {
                Succeeded = true,
                State = "Published",
                LayerId = 1,
                LayerName = command.LayerName,
                ServiceName = command.ServiceName,
            });
        }

        public Task<IReadOnlyList<ServiceLayerPublishTable>> ListTablesAsync(
            string connectionId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ServiceLayerPublishTable>>(
            [
                new ServiceLayerPublishTable
                {
                    Schema = "public",
                    Table = "parcels",
                    GeometryColumn = "geom",
                    GeometryType = geometryType,
                    Srid = 4326,
                    EstimatedRows = 10,
                    Columns = ["id", "name"],
                },
            ]);
    }

    private sealed class OneResourceDataSource(string resourceId, string name) : IOperateTransitionDataSource
    {
        private readonly OperateServiceDetail _service =
            Service("parcels", "FeatureServer, MapServer", new OperateServiceLayer(1, name, "Polygon", resourceId, name));

        public Task<OperateTransitionWorkspace> GetWorkspaceAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new OperateTransitionWorkspace([], [EditPreview(resourceId, name)], [_service], [], []));

        public Task<OperateConnectionSummary?> FindConnectionAsync(string connectionId, CancellationToken cancellationToken = default) =>
            Task.FromResult<OperateConnectionSummary?>(null);

        public Task<OperateResourceEditPreview?> FindResourceEditAsync(string resourceId, CancellationToken cancellationToken = default) =>
            Task.FromResult<OperateResourceEditPreview?>(null);

        public Task<OperateServiceDetail?> FindServiceAsync(string serviceName, CancellationToken cancellationToken = default) =>
            Task.FromResult<OperateServiceDetail?>(_service);
    }
}
