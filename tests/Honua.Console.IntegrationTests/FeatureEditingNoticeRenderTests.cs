using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Components.Operate;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed class FeatureEditingNoticeRenderTests
{
    private const string FeatureServerUrl = "https://honua.test/rest/services/parks/FeatureServer";

    private static readonly OperateLayerExposure[] ParksExposure =
    [
        new(new OperateServiceDetail("parks", "Parks", "FeatureServer, OgcFeatures", "Running", "honua-server", [], [],
            [new("FeatureServer", FeatureServerUrl, "Enabled"), new("OgcFeatures", "https://honua.test/ogc/features", "Enabled")]),
            new OperateServiceLayer(7, "Parks", "Point", "conn-1-layer-7", "parks") { ServiceLayerIndex = new ServiceLayerIndex(0) })
    ];

    [Fact]
    public void EditableLayerSaysEditingIsOnAndGivesItsEditingUrls()
    {
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;

        var notice = context.Render<FeatureEditingNotice>(parameters => parameters
            .Add(component => component.Exposures, ParksExposure)
            .Add(component => component.Settings, EditableSettings));

        Assert.Contains("edited in GIS desktop and mobile clients", notice.Markup);
        Assert.StartsWith("FeatureServer editing is on", notice.Find("[data-feature-editing-state]").TextContent);
        var urls = notice.FindAll("[data-feature-editing-urls] code").Select(code => code.TextContent).ToArray();
        Assert.Equal([$"{FeatureServerUrl}/0", "https://honua.test/ogc/features"], urls);
        Assert.Equal(2, notice.FindAll("[data-console-copy]").Count);
    }

    [Fact]
    public void ReadOnlyLayerSaysEditingIsOffAndHowToTurnItOn()
    {
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;

        var notice = context.Render<FeatureEditingNotice>(parameters => parameters
            .Add(component => component.Exposures, ParksExposure)
            .Add(component => component.Settings, ReadOnlySettings));

        var state = notice.Find("[data-feature-editing-state]").TextContent;
        Assert.StartsWith("FeatureServer editing is off", state);
        Assert.Contains("Allow update", state);
        Assert.Contains("Settings & Editing", state);
    }

    [Fact]
    public void DatasetPageSaysWhereFeaturesAreEditedWithoutHoldWording() =>
        AssertDatasetPageSaysWhereFeaturesAreEdited(new ConsoleV4Options { Enabled = false });

    [Fact]
    public void V4DatasetPageSaysWhereFeaturesAreEditedWithoutHoldWording() =>
        AssertDatasetPageSaysWhereFeaturesAreEdited(new ConsoleV4Options { Enabled = true });

    private static void AssertDatasetPageSaysWhereFeaturesAreEdited(ConsoleV4Options layout)
    {
        using var context = new BunitContext();
        context.AddConsoleNotifications();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddSingleton(new ConsoleAgentContextRegistry());
        context.Services.AddSingleton(layout);
        context.Services.AddSingleton<NavigationManager>(new MountedNavigationManager("/console/", "operate/data"));
        context.Services.AddSingleton<IOperateTransitionDataSource>(new DatasetDataSource());

        var page = context.Render<OperateResourceDetailPage>(parameters => parameters.Add(component => component.ResourceId, "parcels"));

        page.WaitForAssertion(() => Assert.Single(page.FindAll("[data-feature-editing]")));
        Assert.DoesNotContain("Metadata v2 resource edit contract", page.Markup);
        Assert.DoesNotContain("Keep edits blocked in Console", page.Markup);
        Assert.Contains("The Console manages the layer, not its features.", page.Markup);
    }

    private static readonly ConsoleLayerSettingsSnapshot ReadOnlySettings = new()
    {
        Hydrated = true,
        EditingHydrated = true,
        AllowCreate = false,
        AllowUpdate = false,
        AllowDelete = false
    };

    private static readonly ConsoleLayerSettingsSnapshot EditableSettings = ReadOnlySettings with { AllowUpdate = true };
}
