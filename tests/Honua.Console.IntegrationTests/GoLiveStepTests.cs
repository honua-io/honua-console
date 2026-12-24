using Bunit;
using Honua.Console.Shell.Components.Operate;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed class GoLiveStepTests
{
    private const string ServiceName = "parcels";

    [Fact]
    public void Apply_SetsExactlyTheChosenProtocolsAndVisibilityAndRendersTheLiveRoutes()
    {
        using var ctx = NewContext();
        var services = Bind(ctx, new RecordingServiceConfiguration(Settings));

        var cut = ApplyGoLive(ctx, FlowEnablingOgcFeatures(PublishVisibility.Public));

        Assert.Equal(ServiceName, services.LastProtocols?.ServiceName);
        Assert.Equal(["FeatureServer", "OgcFeatures"], services.LastProtocols?.EnabledProtocols);
        Assert.Equal(ServiceName, services.LastAccessPolicy?.ServiceName);
        Assert.True(services.LastAccessPolicy?.AllowAnonymous);
        Assert.Equal(
            ["/rest/services/parcels/FeatureServer", "/ogc/features"],
            cut.FindAll("[data-live-route]").Select(route => route.TextContent).ToArray());
        Assert.Single(cut.FindAll("[data-go-live-done]"));
        Assert.Empty(cut.FindAll("[data-step-error]"));
    }

    [Theory]
    [InlineData(PublishVisibility.Public, true, null)]
    [InlineData(PublishVisibility.Org, false, new string[0])]
    [InlineData(PublishVisibility.Private, false, new[] { "admin" })]
    public void Apply_VisibilityChange_SendsOnlyTheReadAccessFields(PublishVisibility visibility, bool anonymous, string[]? roles)
    {
        using var ctx = NewContext();
        var services = Bind(ctx, new RecordingServiceConfiguration(RestrictedSettings));

        var cut = ApplyGoLive(ctx, Flow(visibility, RestrictedSettings));

        var sent = Assert.IsType<ServiceAccessPolicyCommand>(services.LastAccessPolicy);
        Assert.Equal(anonymous, sent.AllowAnonymous);
        Assert.Equal(roles, sent.AllowedRoles);
        Assert.Null(sent.AllowedWriteRoles);
        Assert.Null(sent.AllowAnonymousWrite);
        Assert.Null(services.LastProtocols);
        Assert.True(cut.Find("input[value='Keep']").HasAttribute("checked"));
    }

    [Fact]
    public void Apply_WithoutChanges_SendsNoUpdatesAndShowsTheCurrentRoutes()
    {
        using var ctx = NewContext();
        var settings = RestrictedSettings with { EnabledProtocols = ["FeatureServer", "VectorTileServer", "Grpc"] };
        var services = Bind(ctx, new RecordingServiceConfiguration(settings));
        var cut = RenderGoLive(ctx, Flow(visibility: null, settings));
        Assert.Single(cut.FindAll("[data-no-changes]"));

        cut.Find("[data-go-live-apply]").Click();

        Assert.Null(services.LastProtocols);
        Assert.Null(services.LastAccessPolicy);
        Assert.Equal(
            ["/rest/services/parcels/FeatureServer", "/rest/services/parcels/VectorTileServer"],
            cut.FindAll("[data-live-route]").Select(route => route.TextContent));
        Assert.Contains("No single service URL", cut.Find("[data-protocol-result='Grpc']").TextContent, StringComparison.Ordinal);
        Assert.Single(cut.FindAll("[data-go-live-done]"));
    }

    [Fact]
    public void Apply_ProtocolChange_ListsTheChangeAndKeepsEveryOtherEnabledProtocol()
    {
        using var ctx = NewContext();
        var settings = Settings with { EnabledProtocols = ["FeatureServer", "MapServer", "Grpc", "FutureProtocol"] };
        var services = Bind(ctx, new RecordingServiceConfiguration(settings));
        var flow = Flow(visibility: null, settings);
        flow.EnabledProtocols = ["FeatureServer", "Wms", "Grpc", "FutureProtocol"];
        var cut = RenderGoLive(ctx, flow);
        Assert.Contains("WMS", cut.Find("[data-protocols-turning-on]").TextContent, StringComparison.Ordinal);
        Assert.Contains("MapServer", cut.Find("[data-protocols-turning-off]").TextContent, StringComparison.Ordinal);

        cut.Find("[data-go-live-apply]").Click();

        Assert.Equal(["FeatureServer", "Wms", "FutureProtocol", "Grpc"], services.LastProtocols?.EnabledProtocols);
        Assert.Null(services.LastAccessPolicy);
        Assert.Contains("Turned off", cut.Find("[data-protocol-result='MapServer']").TextContent, StringComparison.Ordinal);
        Assert.Single(cut.FindAll("[data-no-changes]"));
    }

    [Fact]
    public void Apply_ProtocolTheServerKeptEnabled_IsNotReportedAsTurnedOff()
    {
        using var ctx = NewContext();
        var settings = Settings with { EnabledProtocols = ["FeatureServer", "MapServer"] };
        Bind(ctx, new RecordingServiceConfiguration(settings) { EnabledAfterUpdate = ["FeatureServer", "MapServer"] });
        var flow = Flow(visibility: null, settings);
        flow.EnabledProtocols = ["FeatureServer"];
        var cut = RenderGoLive(ctx, flow);

        cut.Find("[data-go-live-apply]").Click();

        var mapServer = cut.Find("[data-protocol-result='MapServer']");
        Assert.Equal("failed", mapServer.GetAttribute("data-state"));
        Assert.Contains("Still enabled", mapServer.TextContent, StringComparison.Ordinal);
        Assert.Empty(cut.FindAll("[data-go-live-done]"));
    }

    [Fact]
    public void Apply_AfterAnotherReview_KeepsProtocolsChangedElsewhere()
    {
        using var ctx = NewContext();
        var reviewed = Settings with { EnabledProtocols = ["FeatureServer", "MapServer"] };
        var services = Bind(ctx, new RecordingServiceConfiguration(reviewed));
        var flow = Flow(visibility: null, reviewed);
        flow.EnabledProtocols = ["FeatureServer", "Wms"];
        var cut = RenderGoLive(ctx, flow);
        services.Settings = reviewed with { EnabledProtocols = ["FeatureServer", "MapServer", "Grpc"] };

        cut.Find("[data-go-live-apply]").Click();
        Assert.Null(services.LastProtocols);
        cut.Find("[data-go-live-apply]").Click();

        Assert.Equal(["FeatureServer", "Wms", "Grpc"], services.LastProtocols?.EnabledProtocols);
    }

    public static TheoryData<ServiceSettingsView, string> CurrentAccess => new()
    {
        { Settings with { HasAccessPolicy = true, AllowAnonymous = true }, "Anonymous reading: on · Read roles: none set" },
        { Settings with { HasAccessPolicy = true }, "Anonymous reading: off · Read roles: none set" },
        { RestrictedSettings, "Anonymous reading: off · Read roles: police, fire" },
        { Settings, "No service policy is set." },
    };

    [Theory]
    [MemberData(nameof(CurrentAccess))]
    public void GoLive_ShowsTheCurrentAccessAndKeepsItByDefault(ServiceSettingsView settings, string expected)
    {
        using var ctx = NewContext();
        var services = Bind(ctx, new RecordingServiceConfiguration(settings));

        var cut = RenderGoLive(ctx, Flow(visibility: null, settings));

        Assert.Equal(expected, cut.Find("[data-current-access] strong").TextContent);
        Assert.True(cut.Find("input[value='Keep']").HasAttribute("checked"));
        Assert.Empty(cut.FindAll("[data-access-change]"));

        cut.Find("[data-go-live-apply]").Click();

        Assert.Null(services.LastAccessPolicy);
        Assert.Contains("Unchanged", cut.Find("[data-visibility-result]").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void GoLive_ChoosingOrgOnARestrictedService_ListsTheOldAndNewReadRoles()
    {
        using var ctx = NewContext();
        Bind(ctx, new RecordingServiceConfiguration(RestrictedSettings));
        var cut = RenderGoLive(ctx, Flow(visibility: null, RestrictedSettings));

        cut.Find("input[value='Org']").Change("Org");

        var change = cut.Find("[data-access-change]");
        Assert.Equal("true", change.GetAttribute("data-widens-access"));
        Assert.Equal(
            "Service policy changes: Anonymous reading: off · Read roles: police, fire → Anonymous reading: off · Read roles: none set",
            string.Join(' ', change.QuerySelector("p")!.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));
        Assert.Equal("Write roles: none set. This change can also affect editing.", cut.Find("[data-write-effect]").TextContent);
    }

    [Theory]
    [InlineData("Public", "Anonymous reading: on · Read roles: unchanged")]
    [InlineData("Org", "Anonymous reading: off · Read roles: none set")]
    [InlineData("Private", "Anonymous reading: off · Read roles: admin")]
    public void GoLive_DescribesEachChoiceByThePolicyItSets(string choice, string expected)
    {
        using var ctx = NewContext();
        Bind(ctx, new RecordingServiceConfiguration(RestrictedSettings));

        var cut = RenderGoLive(ctx, Flow(visibility: null, RestrictedSettings));

        Assert.Equal(expected, cut.Find($"input[value='{choice}']").ParentElement!.QuerySelector("small")!.TextContent);
        Assert.Equal(
            "This is the service policy only. Layer policies, role grants, shared groups, API key permissions and administrator or editor roles also decide who can read or edit.",
            cut.Find("[data-service-policy-only]").TextContent);
    }

    [Fact]
    public void GoLive_NarrowingAccess_IsShownWithoutTheWideningWarning()
    {
        using var ctx = NewContext();
        var settings = Settings with { HasAccessPolicy = true, AllowAnonymous = true, AllowedWriteRoles = ["editor"] };
        Bind(ctx, new RecordingServiceConfiguration(settings));

        var cut = RenderGoLive(ctx, Flow(PublishVisibility.Private, settings));

        Assert.Equal("false", cut.Find("[data-access-change]").GetAttribute("data-widens-access"));
        Assert.Empty(cut.FindAll("[data-write-effect]"));
    }

    [Fact]
    public void Apply_WhenTheServiceChangedAfterReview_SendsNoUpdatesAndAsksForReview()
    {
        using var ctx = NewContext();
        var services = Bind(ctx, new RecordingServiceConfiguration(Settings));
        var cut = RenderGoLive(ctx, FlowEnablingOgcFeatures(PublishVisibility.Public));
        services.Settings = RestrictedSettings;

        cut.Find("[data-go-live-apply]").Click();

        Assert.Null(services.LastProtocols);
        Assert.Null(services.LastAccessPolicy);
        Assert.Contains("changed since you reviewed it", cut.Find("[data-go-live-notice]").TextContent, StringComparison.Ordinal);
        Assert.Contains("police, fire", cut.Find("[data-current-access]").TextContent, StringComparison.Ordinal);
        Assert.Empty(cut.FindAll("[data-publish-results]"));

        cut.Find("[data-go-live-apply]").Click();

        Assert.True(services.LastAccessPolicy?.AllowAnonymous);
    }

    [Fact]
    public void Apply_WhenSettingsCannotBeRead_SendsNoUpdates()
    {
        using var ctx = NewContext();
        var services = Bind(ctx, new RecordingServiceConfiguration(Settings));
        var cut = RenderGoLive(ctx, FlowEnablingOgcFeatures(PublishVisibility.Public));
        services.Settings = ServiceSettingsView.Unbound(ServiceName, "Forbidden by honua-server.");

        cut.Find("[data-go-live-apply]").Click();

        Assert.Null(services.LastProtocols);
        Assert.Null(services.LastAccessPolicy);
        Assert.Contains("Forbidden by honua-server.", cut.Find("[data-go-live-notice]").TextContent, StringComparison.Ordinal);
        Assert.Empty(cut.FindAll("[data-publish-results]"));
    }

    [Fact]
    public void Apply_ProtocolTheServerDidNotEnable_IsReportedAsNotLive()
    {
        using var ctx = NewContext();
        Bind(ctx, new RecordingServiceConfiguration(Settings) { EnabledAfterUpdate = ["FeatureServer"] });

        var cut = ApplyGoLive(ctx, FlowEnablingOgcFeatures(PublishVisibility.Org));

        Assert.Equal("succeeded", cut.Find("[data-protocol-result='FeatureServer']").GetAttribute("data-state"));
        var ogc = cut.Find("[data-protocol-result='OgcFeatures']");
        Assert.Equal("failed", ogc.GetAttribute("data-state"));
        Assert.Contains("Not enabled", ogc.TextContent, StringComparison.Ordinal);
        Assert.Single(cut.FindAll("[data-step-error]"));
        Assert.Empty(cut.FindAll("[data-go-live-done]"));
    }

    [Fact]
    public void Apply_ProtocolMissingFromTheReadBack_IsReportedAsNotLiveEvenWhenTheUpdateListedIt()
    {
        using var ctx = NewContext();
        var acceptedButNotServed = new ServiceConfigurationResult
        {
            Succeeded = true,
            State = "Updated",
            EnabledProtocols = ["FeatureServer", "OgcFeatures"],
        };
        Bind(ctx, new RecordingServiceConfiguration(Settings) { ProtocolsResult = acceptedButNotServed });

        var cut = ApplyGoLive(ctx, FlowEnablingOgcFeatures(PublishVisibility.Org));

        var ogc = cut.Find("[data-protocol-result='OgcFeatures']");
        Assert.Equal("failed", ogc.GetAttribute("data-state"));
        Assert.Contains("Not enabled", ogc.TextContent, StringComparison.Ordinal);
        Assert.Empty(cut.FindAll("[data-go-live-done]"));
    }

    [Fact]
    public void Apply_RejectedProtocolUpdate_ShowsTheServerStateAndDetail()
    {
        using var ctx = NewContext();
        Bind(ctx, new RecordingServiceConfiguration(Settings) { ProtocolsResult = Rejected("Invalid protocol(s): OgcFeatures.") });

        var cut = ApplyGoLive(ctx, FlowEnablingOgcFeatures(PublishVisibility.Org));

        Assert.All(cut.FindAll("[data-protocol-result]"), row =>
        {
            Assert.Equal("failed", row.GetAttribute("data-state"));
            Assert.Contains("Rejected", row.TextContent, StringComparison.Ordinal);
            Assert.Contains("Invalid protocol(s): OgcFeatures.", row.TextContent, StringComparison.Ordinal);
        });
        Assert.Empty(cut.FindAll("[data-live-route]"));
        Assert.Equal("succeeded", cut.Find("[data-visibility-result]").GetAttribute("data-state"));
    }

    [Fact]
    public void Apply_RejectedVisibility_KeepsTheLiveProtocolsAndFlagsTheFailure()
    {
        using var ctx = NewContext();
        Bind(ctx, new RecordingServiceConfiguration(Settings) { AccessPolicyResult = Rejected("Service 'parcels' not found.") });

        var cut = ApplyGoLive(ctx, FlowEnablingOgcFeatures(PublishVisibility.Public));

        Assert.Equal(2, cut.FindAll("[data-live-route]").Count);
        var visibility = cut.Find("[data-visibility-result]");
        Assert.Equal("failed", visibility.GetAttribute("data-state"));
        Assert.Contains("Service 'parcels' not found.", visibility.TextContent, StringComparison.Ordinal);
        Assert.Single(cut.FindAll("[data-step-error]"));
    }

    [Fact]
    public void Apply_UsesTheVisibilityApprovedAtApply_AndLocksTheFormWhileItRuns()
    {
        using var ctx = NewContext();
        var gate = new TaskCompletionSource();
        var services = Bind(ctx, new RecordingServiceConfiguration(Settings) { ProtocolsGate = gate.Task });
        var flow = FlowEnablingOgcFeatures(PublishVisibility.Private);

        var cut = RenderGoLive(ctx, flow);
        cut.Find("[data-go-live-apply]").Click();
        Assert.True(cut.Find("[data-visibility]").HasAttribute("disabled"));
        Assert.True(cut.Find("button:not([data-go-live-apply])").HasAttribute("disabled"));
        flow.Visibility = PublishVisibility.Public;
        gate.SetResult();

        cut.WaitForAssertion(() => Assert.NotNull(services.LastAccessPolicy));
        Assert.False(services.LastAccessPolicy!.AllowAnonymous);
        Assert.Equal(["admin"], services.LastAccessPolicy.AllowedRoles);
    }

    [Fact]
    public void Apply_DisabledLayer_IsReportedInsteadOfLive()
    {
        using var ctx = NewContext();
        Bind(ctx, new RecordingServiceConfiguration(Settings));
        var flow = FlowEnablingOgcFeatures(PublishVisibility.Public);
        flow.Resource.LayerEnabled = false;

        var cut = RenderGoLive(ctx, flow);
        cut.Find("[data-go-live-apply]").Click();

        var layer = cut.Find("[data-layer-result]");
        Assert.Equal("failed", layer.GetAttribute("data-state"));
        Assert.Contains("Disabled", layer.TextContent, StringComparison.Ordinal);
        Assert.Empty(cut.FindAll("[data-go-live-done]"));
        Assert.Single(cut.FindAll("[data-step-error]"));
    }

    [Fact]
    public void GoLive_SaysTheStyleIsNotApplied()
    {
        using var ctx = NewContext();
        Bind(ctx, new RecordingServiceConfiguration(Settings));

        var cut = RenderGoLive(ctx, FlowEnablingOgcFeatures(PublishVisibility.Org));

        Assert.Contains("does not apply a style", cut.Find("[data-style-not-applied]").TextContent, StringComparison.Ordinal);
        Assert.Single(cut.FindAll("a[href='/operate/layers/conn-1-layer-7/style']"));
    }

    private static BunitContext NewContext()
    {
        var ctx = new BunitContext();
        ctx.AddConsoleNotifications();
        return ctx;
    }

    private static RecordingServiceConfiguration Bind(BunitContext ctx, RecordingServiceConfiguration services)
    {
        ctx.Services.AddSingleton<IServiceConfigurationOperation>(services);
        return services;
    }

    private static IRenderedComponent<GoLiveStep> RenderGoLive(BunitContext ctx, DataToPublishFlowState flow) =>
        ctx.Render<GoLiveStep>(parameters => parameters.Add(step => step.Flow, flow));

    private static IRenderedComponent<GoLiveStep> ApplyGoLive(BunitContext ctx, DataToPublishFlowState flow)
    {
        var cut = RenderGoLive(ctx, flow);
        cut.Find("[data-go-live-apply]").Click();
        return cut;
    }

    private static ServiceSettingsView Settings { get; } =
        new() { Bound = true, ServiceName = ServiceName, EnabledProtocols = ["FeatureServer"] };

    private static ServiceSettingsView RestrictedSettings { get; } =
        Settings with { HasAccessPolicy = true, AllowedRoles = ["police", "fire"] };

    private static DataToPublishFlowState FlowEnablingOgcFeatures(PublishVisibility visibility)
    {
        var flow = Flow(visibility, Settings);
        flow.EnabledProtocols = ["FeatureServer", "OgcFeatures"];
        return flow;
    }

    private static DataToPublishFlowState Flow(PublishVisibility? visibility, ServiceSettingsView settings)
    {
        var flow = new DataToPublishFlowState
        {
            Resource = new ResourceStaging { ResourceId = "conn-1-layer-7", Name = "Parcels" },
            ServiceName = ServiceName,
            Step = FlowStep.GoLive,
        };
        flow.StartFrom(settings);
        flow.Visibility = visibility;
        return flow;
    }

    private static ServiceConfigurationResult Rejected(string detail) =>
        new() { Succeeded = false, State = "Rejected", Detail = detail };
}
