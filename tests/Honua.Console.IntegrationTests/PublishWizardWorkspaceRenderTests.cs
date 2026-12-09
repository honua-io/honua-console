using Bunit;
using System.Net;
using Honua.Console.Shell.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Honua.Console.Contracts;
using Honua.Console.Shell.Components;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

// A hard-coded connection name 404s on deployments that do not own it, so the fixture rejects that literal.
public sealed partial class PublishWizardWorkspaceRenderTests
{
    private static Bunit.BunitContext NewContext(
        IOperateTransitionDataSource? operateData = null,
        IServiceLayerPublishOperation? publishOperation = null)
    {
        var ctx = new Bunit.BunitContext();
        ctx.AddConsoleNotifications();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton(operateData ?? new UnsupportedOperateTransitionDataSource());
        ctx.Services.AddSingleton(publishOperation ?? new UnsupportedServiceLayerPublishOperation());
        return ctx;
    }

    [Fact]
    public void ServiceStep_ListsTheServersServices_NotASeededTree()
    {
        using var ctx = NewContext(StubOperateData.WithFixtures());
        var cut = ctx.Render<PublishWizardWorkspace>();

        var stepper = cut.Find("ol.publish-stepper");
        Assert.Contains("Service", stepper.TextContent, StringComparison.Ordinal);
        Assert.Contains("Layer", stepper.TextContent, StringComparison.Ordinal);
        Assert.Contains("Review", stepper.TextContent, StringComparison.Ordinal);

        // The tree rows are the stub's services, and nothing else.
        var rows = cut.FindAll("[data-publish-tree-row]");
        Assert.Equal(2, rows.Count);
        Assert.Contains("hydrology-fs", rows[0].TextContent, StringComparison.Ordinal);
        Assert.Contains("FeatureServer", rows[0].TextContent, StringComparison.Ordinal);
        Assert.Contains("2 layers", rows[0].TextContent, StringComparison.Ordinal);
        Assert.Contains("basemaps-ms", rows[1].TextContent, StringComparison.Ordinal);
        Assert.All(rows, row => Assert.Equal("false", row.GetAttribute("aria-pressed")));
        rows[0].Click();
        Assert.Equal(new string?[] { "true", "false" }, cut.FindAll("[data-publish-tree-row]").Select(r => r.GetAttribute("aria-pressed")).ToArray());

        // Mode and service-mode toggles carry explicit true/false, never an empty aria-pressed.
        Assert.Equal(new string?[] { "true", "false" }, cut.FindAll(".publish-mode-option").Select(b => b.GetAttribute("aria-pressed")).ToArray());
        Assert.Equal(new string?[] { "true", "false" }, cut.FindAll("button.publish-segment-option").Select(b => b.GetAttribute("aria-pressed")).ToArray());
        cut.FindAll("button.publish-segment-option")[1].Click();
        Assert.Equal(new string?[] { "false", "true" }, cut.FindAll("button.publish-segment-option").Select(b => b.GetAttribute("aria-pressed")).ToArray());
    }

    [Fact]
    public void ServiceStep_WithFailedBinding_RendersRecoveryInsteadOfClaimingEmpty()
    {
        using var ctx = NewContext();
        var cut = ctx.Render<PublishWizardWorkspace>();

        Assert.Empty(cut.FindAll("[data-publish-tree-row]"));
        Assert.Empty(cut.FindAll("[data-publish-tree-empty]"));
        Assert.Single(cut.FindAll("[data-connection-notice]"));
    }

    [Fact]
    public async Task ServiceStep_RetryKeepsRecoveryVisibleUntilCatalogReadSettles()
    {
        var data = StubOperateData.WithFixtures();
        var services = await data.GetServicesViewAsync();
        data.OnServicesReadAsync = () => Task.FromException<OperateServicesView>(new HttpRequestException("Read failed"));
        using var ctx = NewContext(data);
        var cut = ctx.Render<PublishWizardWorkspace>();
        cut.WaitForAssertion(() => Assert.Single(cut.FindAll("[data-connection-notice]")));

        var pending = new TaskCompletionSource<OperateServicesView>(TaskCreationOptions.RunContinuationsAsynchronously);
        data.OnServicesReadAsync = () => pending.Task;
        cut.Find("[data-connection-notice] button").Click();
        Assert.Equal("Reading…", cut.Find("[data-connection-notice] button").TextContent);
        Assert.Empty(cut.FindAll("[data-publish-tree-empty]"));
        pending.SetException(new HttpRequestException("Read failed again"));
        cut.WaitForAssertion(() => Assert.Contains("Attempt 2 did not complete", cut.Find("[role=status]").TextContent));

        data.OnServicesReadAsync = () => Task.FromResult(services);
        cut.Find("[data-connection-notice] button").Click();
        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll("[data-publish-tree-row]").Count));
        Assert.Empty(cut.FindAll("[data-connection-notice]"));
    }

    [Fact]
    public void ServiceStep_SuccessfulEmptyReadCanShowEmptyCatalog()
    {
        using var ctx = NewContext(StubOperateData.Empty());
        var cut = ctx.Render<PublishWizardWorkspace>();
        Assert.Single(cut.FindAll("[data-publish-tree-empty]"));
        Assert.Empty(cut.FindAll("[data-connection-notice]"));
        Assert.Empty(cut.FindAll("[data-publish-tree-row]"));
    }

    [Fact]
    public void ServiceRail_ReportsTheSelectedServicesOwnFacts()
    {
        using var ctx = NewContext(StubOperateData.WithFixtures());
        var cut = ctx.Render<PublishWizardWorkspace>();

        cut.FindAll("[data-publish-tree-row]")[0].Click();

        var rail = cut.Find(".publish-wizard-rail").TextContent;
        Assert.Contains("You're publishing into", rail, StringComparison.Ordinal);
        Assert.Contains("hydrology-fs", rail, StringComparison.Ordinal);
        Assert.Contains("running", rail, StringComparison.Ordinal);

        // The old rail asserted a CRS, an anonymous-access flag and a capability list that no
        // contract supplied. Nothing may claim them now.
        Assert.DoesNotContain("EPSG:4326", rail, StringComparison.Ordinal);
        Assert.DoesNotContain("Query, Extract", rail, StringComparison.Ordinal);
    }

    [Fact]
    public void ServiceRail_UsesReportedLayerCountForSummaryOnlyServices()
    {
        var data = StubOperateData.WithFixtures();
        var summaryOnly = new OperateServiceDetail(
            "planning-fs",
            "Planning",
            "FeatureServer",
            "Configured",
            "Canonical metadata",
            [],
            [],
            [])
        {
            ReportedLayerCount = 4
        };
        data.OnServicesReadAsync = () => Task.FromResult(new OperateServicesView([summaryOnly], []));

        using var ctx = NewContext(data);
        var cut = ctx.Render<PublishWizardWorkspace>();

        var row = Assert.Single(cut.FindAll("[data-publish-tree-row]"));
        Assert.Contains("4 layers", row.TextContent, StringComparison.Ordinal);

        row.Click();
        var rail = cut.Find(".publish-wizard-rail");
        Assert.Contains("You're publishing into", rail.TextContent, StringComparison.Ordinal);
        Assert.Contains("<dt>Layers</dt><dd>4</dd>", rail.InnerHtml, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LayerStep_ListsTablesForTheChosenConnection()
    {
        var publish = new RecordingPublishOperation();
        using var ctx = NewContext(StubOperateData.WithFixtures(), publish);
        var cut = ctx.Render<PublishWizardWorkspace>();

        await SelectServiceAndAdvanceAsync(cut);

        cut.Find("[data-connection-picker]").Change("conn-a");

        var options = cut.FindAll("[data-table-picker] option");
        Assert.Equal("conn-a", publish.LastListedConnectionId);
        // Placeholder + the two tables the stub reported for that connection.
        Assert.Equal(3, options.Count);
        Assert.Contains("hydro.streams", options[1].TextContent, StringComparison.Ordinal);
        Assert.Contains("hydro.basins", options[2].TextContent, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task QuickPublish_DelayedTablesCannotReplaceTheCurrentConnectionsTables(bool enabled)
    {
        var first = new TaskCompletionSource<IReadOnlyList<ServiceLayerPublishTable>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var publish = new RecordingPublishOperation
        {
            OnListTables = connection => connection == "conn-a" ? first.Task : Task.FromResult<IReadOnlyList<ServiceLayerPublishTable>>([
                new() { Schema = "warehouse", Table = "current", Columns = ["id"] }
            ])
        };
        using var ctx = NewContext(StubOperateData.WithFixtures(), publish);
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = enabled });
        var cut = ctx.Render<OperatePublishLayerPage>();
        var oldChange = cut.InvokeAsync(() => cut.Find("[data-workspace-field='connectionId']").ChangeAsync(new ChangeEventArgs { Value = "conn-a" }));
        cut.WaitForAssertion(() => Assert.Equal("conn-a", publish.LastListedConnectionId));
        await cut.Find("[data-workspace-field='connectionId']").ChangeAsync(new ChangeEventArgs { Value = "conn-b" });
        cut.Find("[data-workspace-field='table']").Change("warehouse.current");
        first.SetResult([new() { Schema = "hydro", Table = "obsolete", Columns = ["old"] }]);
        await oldChange;
        Assert.Contains("warehouse.current", cut.Find("[data-workspace-field='table']").TextContent);
        Assert.DoesNotContain("hydro.obsolete", cut.Markup, StringComparison.Ordinal);
        cut.Find("[data-workspace-field='serviceName']").Input("current-service");
        await cut.Find("[data-workspace-publish]").ClickAsync(new MouseEventArgs());
        var command = Assert.Single(publish.Commands);
        Assert.Equal("conn-b", command.ConnectionId);
        Assert.Equal("warehouse", command.Schema);
        Assert.Equal("current", command.Table);
        Assert.Contains("operate/exports/new?serviceId=current-service&layerId=3",
            cut.Find("[data-published-export-link]").GetAttribute("href"), StringComparison.Ordinal);
        Assert.Equal("7", cut.Find("[data-published-layer-id]").TextContent);
        Assert.Equal("3", cut.Find("[data-published-service-layer-index]").TextContent);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task QuickPublish_ObsoleteTableCompletionCannotClearCurrentLoadingOrRestoreClearedSelection(bool enabled)
    {
        var first = new TaskCompletionSource<IReadOnlyList<ServiceLayerPublishTable>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new TaskCompletionSource<IReadOnlyList<ServiceLayerPublishTable>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var publish = new RecordingPublishOperation { OnListTables = connection => connection == "conn-a" ? first.Task : second.Task };
        using var ctx = NewContext(StubOperateData.WithFixtures(), publish);
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = enabled });
        var cut = ctx.Render<OperatePublishLayerPage>();
        var oldChange = cut.InvokeAsync(() => cut.Find("[data-workspace-field='connectionId']").ChangeAsync(new ChangeEventArgs { Value = "conn-a" }));
        cut.WaitForAssertion(() => Assert.Equal("conn-a", publish.LastListedConnectionId));
        var currentChange = cut.InvokeAsync(() => cut.Find("[data-workspace-field='connectionId']").ChangeAsync(new ChangeEventArgs { Value = "conn-b" }));
        cut.WaitForAssertion(() => Assert.Equal("conn-b", publish.LastListedConnectionId));
        first.SetResult([]);
        await oldChange;
        Assert.Contains("Loading tables", cut.Find("[data-workspace-field='table']").TextContent);
        await cut.Find("[data-workspace-field='connectionId']").ChangeAsync(new ChangeEventArgs { Value = "" });
        Assert.DoesNotContain("Loading tables", cut.Find("[data-workspace-field='table']").TextContent);
        second.SetResult([new() { Schema = "warehouse", Table = "obsolete", Columns = ["id"] }]);
        await currentChange;
        Assert.Single(cut.FindAll("[data-workspace-field='table'] option"));
        Assert.True(cut.Find("[data-workspace-field='table']").HasAttribute("disabled"));
        Assert.DoesNotContain("warehouse.obsolete", cut.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LayerRail_DescribesTheSelectedTableFromTheServersOwnMetadata()
    {
        using var ctx = NewContext(StubOperateData.WithFixtures(), new RecordingPublishOperation());
        var cut = ctx.Render<PublishWizardWorkspace>();

        await SelectServiceAndAdvanceAsync(cut);
        cut.Find("[data-connection-picker]").Change("conn-a");
        cut.Find("[data-table-picker]").Change("hydro.streams");

        var rail = cut.Find(".publish-wizard-rail").TextContent;
        Assert.Contains("hydro.streams", rail, StringComparison.Ordinal);
        Assert.Contains("the_geom", rail, StringComparison.Ordinal);
        Assert.Contains("LineString", rail, StringComparison.Ordinal);
        Assert.Contains("3857", rail, StringComparison.Ordinal);
        Assert.Contains("4,096", rail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Publish_SendsTheOperatorsSelectionWithServerDefaultFields()
    {
        var publish = new RecordingPublishOperation();
        using var ctx = NewContext(StubOperateData.WithFixtures(), publish);
        var cut = ctx.Render<PublishWizardWorkspace>();

        await SelectServiceAndAdvanceAsync(cut);
        cut.Find("[data-connection-picker]").Change("conn-a");
        cut.Find("[data-table-picker]").Change("hydro.streams");
        await ContinueAsync(cut);
        await FinishAsync(cut);

        var command = Assert.Single(publish.Commands);
        Assert.Equal("conn-a", command.ConnectionId);
        Assert.Equal("hydro", command.Schema);
        Assert.Equal("streams", command.Table);
        Assert.Equal("streams", command.LayerName);
        Assert.Equal("hydrology-fs", command.ServiceName);
        Assert.Equal("the_geom", command.GeometryColumn);
        Assert.Equal("LineString", command.GeometryType);
        Assert.Equal(3857, command.Srid);
        Assert.Empty(command.Fields);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task QuickPublish_UsesServerDefaultFieldsForImportedTables(bool enabled)
    {
        var publish = new RecordingPublishOperation
        {
            OnListTables = _ => Task.FromResult<IReadOnlyList<ServiceLayerPublishTable>>([
                new() { Schema = "imports", Table = "requests", Columns = ["id", "name", "rank", "properties", "created_at", "geom"] }
            ])
        };
        using var ctx = NewContext(StubOperateData.WithFixtures(), publish);
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = enabled });
        var cut = ctx.Render<OperatePublishLayerPage>();
        await cut.Find("[data-workspace-field='connectionId']").ChangeAsync(new ChangeEventArgs { Value = "conn-a" });
        cut.Find("[data-workspace-field='table']").Change("imports.requests");
        cut.Find("[data-workspace-field='serviceName']").Input("requests-service");
        await cut.Find("[data-workspace-publish]").ClickAsync(new MouseEventArgs());

        var command = Assert.Single(publish.Commands);
        Assert.Equal("imports", command.Schema);
        Assert.Equal("requests", command.Table);
        Assert.Empty(command.Fields);
    }

    [Fact]
    public async Task ReviewStep_LeavesServerAssignedFactsUnclaimedUntilThePublishLands()
    {
        using var ctx = NewContext(StubOperateData.WithFixtures(), new RecordingPublishOperation());
        var cut = ctx.Render<PublishWizardWorkspace>();

        await SelectServiceAndAdvanceAsync(cut);
        cut.Find("[data-connection-picker]").Change("conn-a");
        cut.Find("[data-table-picker]").Change("hydro.streams");
        await ContinueAsync(cut);

        var review = cut.Find("[data-quick-step=\"review\"]").TextContent;
        Assert.Contains("assigned by the server on publish", review, StringComparison.Ordinal);
        Assert.Contains("assigned on publish", review, StringComparison.Ordinal);

        // No URL is previewed before the server has assigned the slot.
        Assert.Empty(cut.FindAll("[data-url-preview]"));
    }

    [Fact]
    public async Task Publish_SurfacesTheServersRejectionInsteadOfClaimingSuccess()
    {
        var publish = new RecordingPublishOperation(new ServiceLayerPublishResult
        {
            Succeeded = false,
            State = "Not found",
            Detail = "The requested resource was not found."
        });
        using var ctx = NewContext(StubOperateData.WithFixtures(), publish);
        var cut = ctx.Render<PublishWizardWorkspace>();

        await SelectServiceAndAdvanceAsync(cut);
        cut.Find("[data-connection-picker]").Change("conn-a");
        cut.Find("[data-table-picker]").Change("hydro.streams");
        await ContinueAsync(cut);
        await FinishAsync(cut);

        var callout = cut.Find("[data-publish-result]");
        Assert.Equal("not-found", callout.GetAttribute("data-publish-state"));
        Assert.Contains("was not found", callout.TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void AuthorFirstMode_DeclaresItselfUnwiredRatherThanRenderingInventedSteps()
    {
        using var ctx = NewContext(StubOperateData.WithFixtures());
        var cut = ctx.Render<PublishWizardWorkspace>();

        cut.FindAll(".publish-mode-option")
            .Single(b => b.TextContent.Contains("Author dataset first", StringComparison.Ordinal))
            .Click();

        Assert.Contains("This flow is not wired yet", cut.Markup, StringComparison.Ordinal);

        // The retired author-first steps invented a compatibility matrix, a slot id, field aliases,
        // an access summary and a projection preview. None of them may render.
        Assert.Empty(cut.FindAll("[data-author-step]"));
        Assert.DoesNotContain("data-projection-controls", cut.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("map-preview-labels", cut.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Wizard_NeverRendersTheRetiredMockupFixtures()
    {
        // The fixture guard. Each literal below was rendered by the pre-fix wizard as though it were
        // live publication state; a regression that reintroduces any of them fails here rather than
        // reaching an operator.
        string[] retired =
        [
            "prod-postgis",
            "parcels_2024",
            "public-works-fs",
            "1,284,021",
            "honua.example.gov",
            "PII flagged",
            "owner_name",
            "Cache TTL",
            "1:500",
        ];

        using var ctx = NewContext(StubOperateData.WithFixtures(), new RecordingPublishOperation());
        var cut = ctx.Render<PublishWizardWorkspace>();

        var markup = cut.Markup;

        await SelectServiceAndAdvanceAsync(cut);
        cut.Find("[data-connection-picker]").Change("conn-a");
        cut.Find("[data-table-picker]").Change("hydro.streams");
        markup += cut.Markup;

        await ContinueAsync(cut);
        markup += cut.Markup;

        foreach (var literal in retired)
        {
            Assert.DoesNotContain(literal, markup, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Theory]
    [InlineData("unchanged")]
    [InlineData("after-publish")]
    [InlineData("after-read")]
    public async Task PublishWithOmittedFolderPinsItsAuthorityAndNeverShowsAnotherEnvironmentsUrl(string changeAt)
    {
        var authority = new PublishingAuthority();
        var data = StubOperateData.WithFixtures().WithServiceUrl("https://selected-environment.example/FeatureServer");
        var publish = new RecordingPublishOperation();
        if (changeAt == "after-publish") publish.OnPublish = () => authority.Current = false;
        using var ctx = NewContext(data, publish);
        ctx.Services.AddSingleton<IConsoleAuthorityBindingValidator>(authority);
        var cut = ctx.Render<PublishWizardWorkspace>();
        await SelectServiceAndAdvanceAsync(cut);
        cut.Find("[data-connection-picker]").Change("conn-a");
        cut.Find("[data-table-picker]").Change("hydro.streams");
        await ContinueAsync(cut);
        if (changeAt == "after-read") data.OnServicesRead = () => authority.Current = false;
        await FinishAsync(cut);
        var command = Assert.Single(publish.Commands);
        Assert.False(command.FolderId.IsSpecified);
        Assert.Equal("reviewed-environment", command.AuthorityBinding);
        if (changeAt == "unchanged")
            Assert.Contains("https://selected-environment.example/FeatureServer", cut.Find("[data-url-preview]").TextContent);
        else
        {
            Assert.Empty(cut.FindAll("[data-url-preview]"));
            Assert.Contains("Open Service settings to read current endpoints", cut.Markup);
        }
    }

    [Theory]
    [InlineData(false, "root:", false)]
    [InlineData(false, "folder:transport", false)]
    [InlineData(true, "root:", false)]
    [InlineData(true, "folder:transport", false)]
    [InlineData(false, "root:", true)]
    [InlineData(false, "folder:transport", true)]
    [InlineData(true, "root:", true)]
    [InlineData(true, "folder:transport", true)]
    public async Task PublishingHostsRequireTheReviewedFolderAuthority(bool quickPage, string selection, bool changed)
    {
        var authority = new PublishingAuthority();
        var publish = new RecordingPublishOperation();
        using var ctx = NewContext(StubOperateData.WithFixtures(), publish);
        ctx.Services.AddSingleton<IConsoleAuthorityBindingValidator>(authority);
        ctx.Services.AddSingleton<IConsoleFolderClient>(new PublishingFolders());
        if (quickPage)
        {
            var cut = ctx.Render<OperatePublishLayerPage>();
            cut.Find("[data-workspace-field='connectionId']").Change("conn-a");
            cut.Find("[data-workspace-field='table']").Change("hydro.streams");
            cut.Find("[data-workspace-field='serviceName']").Input("new-service");
            cut.Find("[data-publish-folder]").Change(selection);
            authority.Binding = changed ? "other-environment" : "reviewed-environment";
            await cut.Find("[data-workspace-publish]").ClickAsync(new MouseEventArgs());
            if (changed) Assert.Contains("Refresh Folders", cut.Find("[role='alert']").TextContent);
        }
        else
        {
            var cut = ctx.Render<PublishWizardWorkspace>();
            cut.FindAll("button.publish-segment-option")[1].Click();
            cut.Find("[data-new-service-name]").Input("new-service");
            cut.Find("[data-publish-folder]").Change(selection);
            await ContinueAsync(cut);
            cut.Find("[data-connection-picker]").Change("conn-a");
            cut.Find("[data-table-picker]").Change("hydro.streams");
            await ContinueAsync(cut);
            authority.Binding = changed ? "other-environment" : "reviewed-environment";
            await FinishAsync(cut);
            if (changed) Assert.Contains("Your user or environment changed", cut.Markup);
        }
        Assert.Equal(1, authority.Captures);
        if (changed) Assert.Empty(publish.Commands);
        else
        {
            var command = Assert.Single(publish.Commands);
            Assert.Equal("reviewed-environment", command.AuthorityBinding);
            Assert.True(command.FolderId.IsSpecified);
            Assert.Equal(selection == "root:" ? null : "transport", command.FolderId.Value);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task QuickPublish_RemainsBusyDuringAuthorityCapture(bool enabled)
    {
        var pending = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var authority = new PublishingAuthority { PendingCapture = pending.Task };
        var publish = new RecordingPublishOperation();
        using var ctx = NewContext(StubOperateData.WithFixtures(), publish);
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = enabled });
        ctx.Services.AddSingleton<IConsoleAuthorityBindingValidator>(authority);
        var cut = ctx.Render<OperatePublishLayerPage>();
        cut.Find("[data-workspace-field='connectionId']").Change("conn-a");
        cut.Find("[data-workspace-field='table']").Change("hydro.streams");
        cut.Find("[data-workspace-field='serviceName']").Input("new-service");
        var first = cut.InvokeAsync(() => cut.Find("[data-workspace-publish]").ClickAsync(new MouseEventArgs()));
        cut.WaitForAssertion(() => Assert.Equal(1, authority.Captures));
        var busyDuringCapture = cut.Find("[data-workspace-publish]").HasAttribute("disabled");
        // Dispatch a queued click even though the rendered button should already be disabled.
        var second = cut.InvokeAsync(() => cut.Find("[data-workspace-publish]").TriggerEventAsync("onclick", new MouseEventArgs()));
        pending.SetResult("reviewed-environment");
        await Task.WhenAll(first, second);
        Assert.True(busyDuringCapture);
        Assert.Equal(1, authority.Captures);
        Assert.Single(publish.Commands);
        Assert.False(cut.Find("[data-workspace-publish]").HasAttribute("disabled"));
    }

    private sealed class PublishingFolders : IConsoleFolderClient
    {
        public Task<OperateSectionResult<ConsoleFolderCatalog>> ReadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(OperateSectionResult<ConsoleFolderCatalog>.Allowed(new(
                [new() { Metadata = new() { Id = "transport", Name = "Transport" } }], "\"catalog\"", "reviewed-environment")));
        public Task<ConsoleFolderMutationResult> CreateAsync(ConsoleFolderCatalog catalog, Honua.Sdk.Admin.Models.CreateFolderRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ConsoleFolderMutationResult> UpdateAsync(ConsoleFolderCatalog catalog, string folderId, Honua.Sdk.Admin.Models.UpdateFolderRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ConsoleFolderMutationResult> DeleteAsync(ConsoleFolderCatalog catalog, string folderId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ConsoleFolderMutationResult> MoveAsync(ConsoleFolderCatalog catalog, string serviceName, Honua.Sdk.Admin.Models.MoveServiceRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class PublishingAuthority : IConsoleAuthorityBindingValidator
    {
        public bool Current { get; set; } = true;
        public string? Binding { get; set; } = "reviewed-environment";
        public int Captures { get; private set; }
        public Task<string?>? PendingCapture { get; init; }
        public Task<string?> CaptureAsync(CancellationToken cancellationToken = default)
        {
            Captures++;
            return PendingCapture ?? Task.FromResult(Binding);
        }
        public Task<bool> IsCurrentAsync(string binding, CancellationToken cancellationToken = default) => Task.FromResult(Current && binding == "reviewed-environment");
    }

    [Fact]
    public void ServicePickerAndSelectedServiceNeverCallAnUnresolvedFolderRoot()
    {
        using var ctx = NewContext(StubOperateData.WithFixtures().WithFolder("unresolved", null));
        var cut = ctx.Render<PublishWizardWorkspace>();
        Assert.Equal("Folder unavailable", Assert.Single(cut.FindAll("[data-publish-tree] h4")).TextContent);
        cut.FindAll("[data-publish-tree-row]")[0].Click();
        Assert.Contains("Folder unavailable", cut.Find(".publish-wizard-rail").TextContent);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PublishReadbackRemainsVisibleAndDoesNotRepublish(bool quickPage)
    {
        var publish = new RecordingPublishOperation(new() { State = ConsoleWriteOutcome.UnverifiedState, Detail = ConsoleWriteOutcome.UnverifiedDetail });
        using var ctx = NewContext(StubOperateData.WithFixtures(), publish);
        ctx.Services.AddSingleton<IConsoleAuthorityBindingValidator>(new PublishingAuthority());
        using var http = new HttpClient(new ReadbackHandler());
        using var client = new HonuaAdminOperateHttpClient(http, new(new Uri("https://fixture.invalid/")));
        ctx.Services.AddSingleton<IConsolePublicationNavigationSource>(new ServerConsolePublicationNavigationSource(client));
        ctx.Services.AddSingleton(new ConsoleFolderChanges());
        if (quickPage)
        {
            var cut = ctx.Render<OperatePublishLayerPage>();
            cut.Find("[data-workspace-field='connectionId']").Change("conn-a");
            cut.Find("[data-workspace-field='table']").Change("hydro.streams");
            cut.Find("[data-workspace-field='serviceName']").Input("hydrology-fs");
            await cut.Find("[data-workspace-publish]").ClickAsync(new MouseEventArgs());
            await AssertReadbackAsync(cut, publish);
        }
        else
        {
            var cut = ctx.Render<PublishWizardWorkspace>();
            await SelectServiceAndAdvanceAsync(cut);
            cut.Find("[data-connection-picker]").Change("conn-a");
            cut.Find("[data-table-picker]").Change("hydro.streams");
            await ContinueAsync(cut);
            await FinishAsync(cut);
            await AssertReadbackAsync(cut, publish);
        }
    }

    private static async Task AssertReadbackAsync<TComponent>(IRenderedComponent<TComponent> cut, RecordingPublishOperation publish)
        where TComponent : IComponent
    {
        Assert.Single(publish.Commands);
        await cut.Find("[data-publish-verify]").ClickAsync(new MouseEventArgs());
        var readback = cut.Find("[data-publish-readback]");
        Assert.Contains("hydrology-fs", readback.TextContent);
        Assert.Contains("streams", readback.TextContent);
        Assert.Contains("3 layers", readback.TextContent);
        Assert.Equal("/operate/services/hydrology-fs/settings", cut.Find("[data-publish-readback] a").GetAttribute("href"));
        Assert.Single(publish.Commands);
        await cut.Find("[data-workspace-publish], .publish-wizard-finish").ClickAsync(new MouseEventArgs());
        Assert.Equal(2, publish.Commands.Count);
        Assert.Empty(cut.FindAll("[data-publish-readback]"));
        Assert.Single(cut.FindAll("[data-publish-verify]"));
    }

    private sealed class ReadbackHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""
                    {"success":true,"data":{"items":[{"serviceName":"hydrology-fs","layerCount":3}],"page":1,"pageSize":100,"total":1,"layerTotal":3}}
                    """, System.Text.Encoding.UTF8, "application/json")
            });
    }

    private static async Task SelectServiceAndAdvanceAsync(IRenderedComponent<PublishWizardWorkspace> cut)
    {
        cut.FindAll("[data-publish-tree-row]")[0].Click();
        await ContinueAsync(cut);
    }

    private static Task ContinueAsync(IRenderedComponent<PublishWizardWorkspace> cut)
    {
        cut.Find("button.publish-wizard-next").Click();
        return Task.CompletedTask;
    }

    private static Task FinishAsync(IRenderedComponent<PublishWizardWorkspace> cut)
    {
        cut.Find("button.publish-wizard-finish").Click();
        return Task.CompletedTask;
    }

    private sealed class StubOperateData : IOperateTransitionDataSource
    {
        private readonly OperateTransitionWorkspace _workspace;
        public Action? OnServicesRead { get; set; }
        public Func<Task<OperateServicesView>>? OnServicesReadAsync { get; set; }
        public StubOperateData WithFolder(string? id, string? name) => new(_workspace with
        {
            Services = _workspace.Services.Select(service => service with { FolderId = id, FolderName = name }).ToArray()
        });
        public StubOperateData WithServiceUrl(string url) => new(_workspace with
        {
            Services = _workspace.Services.Select(service => service with
            {
                Endpoints = [new("FeatureServer", url, "Exposed")]
            }).ToArray()
        });
        public Task<OperateServicesView> GetServicesViewAsync(CancellationToken cancellationToken = default)
        {
            OnServicesRead?.Invoke();
            return OnServicesReadAsync?.Invoke() ?? Task.FromResult(new OperateServicesView(_workspace.Services, _workspace.CapabilityStates));
        }

        private StubOperateData(OperateTransitionWorkspace workspace) => _workspace = workspace;

        public static StubOperateData Empty() => new(new OperateTransitionWorkspace([], [], [], [], []));

        public static StubOperateData WithFixtures()
        {
            OperateServiceDetail Service(string name, string type, string status, int layers) =>
                new(
                    name,
                    name,
                    type,
                    status,
                    "server",
                    Enumerable.Range(0, layers)
                        .Select(index => new OperateServiceLayer(
                            index,
                            $"layer-{index}",
                            "LineString",
                            $"res-{index}",
                            $"Resource {index}",
                            null))
                        .ToArray(),
                    [],
                    []);

            var connections = new[]
            {
                new OperateConnectionSummary("conn-a", "hydro-primary", "postgis", "hydro.db", "svc", "Connected", "just now", null),
                new OperateConnectionSummary("conn-b", "warehouse", "duckdb", "wh.db", "svc", "Connected", "just now", null),
            };

            return new StubOperateData(new OperateTransitionWorkspace(
                connections,
                [],
                [Service("hydrology-fs", "FeatureServer", "running", 2), Service("basemaps-ms", "MapServer", "running", 1)],
                [],
                []));
        }

        public Task<OperateTransitionWorkspace> GetWorkspaceAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(_workspace);

        public Task<OperateConnectionSummary?> FindConnectionAsync(string connectionId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_workspace.Connections.FirstOrDefault(c => c.Id == connectionId));

        public Task<OperateResourceEditPreview?> FindResourceEditAsync(string resourceId, CancellationToken cancellationToken = default) =>
            Task.FromResult<OperateResourceEditPreview?>(null);

        public Task<OperateServiceDetail?> FindServiceAsync(string serviceName, CancellationToken cancellationToken = default) =>
            Task.FromResult(_workspace.Services.FirstOrDefault(s => s.Name == serviceName));
    }

    private sealed class RecordingPublishOperation(ServiceLayerPublishResult? result = null) : IServiceLayerPublishOperation
    {
        public List<ServiceLayerPublishCommand> Commands { get; } = [];
        public Action? OnPublish { get; set; }
        public Func<string, Task<IReadOnlyList<ServiceLayerPublishTable>>>? OnListTables { get; set; }

        public string? LastListedConnectionId { get; private set; }

        public Task<ServiceLayerPublishResult> PublishAsync(
            ServiceLayerPublishCommand command,
            CancellationToken cancellationToken = default)
        {
            Commands.Add(command);
            OnPublish?.Invoke();
            return Task.FromResult(result ?? new ServiceLayerPublishResult
            {
                Succeeded = true,
                State = "Published",
                LayerId = 7,
                ServiceLayerIndex = new ServiceLayerIndex(3),
                LayerName = command.LayerName,
                ServiceName = command.ServiceName
            });
        }

        public Task<IReadOnlyList<ServiceLayerPublishTable>> ListTablesAsync(
            string connectionId,
            CancellationToken cancellationToken = default)
        {
            LastListedConnectionId = connectionId;
            if (OnListTables is not null) return OnListTables(connectionId);

            IReadOnlyList<ServiceLayerPublishTable> tables = connectionId == "conn-a"
                ?
                [
                    new ServiceLayerPublishTable
                    {
                        Schema = "hydro",
                        Table = "streams",
                        GeometryColumn = "the_geom",
                        GeometryType = "LineString",
                        Srid = 3857,
                        EstimatedRows = 4096,
                        Columns = ["id", "name", "properties", "created_at", "the_geom"]
                    },
                    new ServiceLayerPublishTable
                    {
                        Schema = "hydro",
                        Table = "basins",
                        GeometryColumn = "geom",
                        GeometryType = "Polygon",
                        Srid = 4326,
                        Columns = ["id", "geom"]
                    }
                ]
                : [];

            return Task.FromResult(tables);
        }
    }
}
