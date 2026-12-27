using System.Net;
using System.Reflection;
using AngleSharp.Dom;
using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Tests;

public sealed class StudioFormBuilderOverhaulTests
{
    [Fact]
    public void Designer_OpensWithThreePaneLayoutAndCategorizedFieldPalette()
    {
        using var ctx = FormBuilderTestHarness.CreateContext(FormBuilderTestHarness.ReadyEditor());

        var page = FormBuilderTestHarness.OpenForm(ctx);

        Assert.NotNull(page.Find("[data-sfb-topbar]"));
        Assert.NotNull(page.Find("[data-sfb-palette]"));
        Assert.NotNull(page.Find("[data-sfb-canvas]"));
        Assert.NotNull(page.Find("[data-sfb-inspector]"));
        Assert.NotNull(page.Find("[data-palette-category='Basic']"));
        Assert.NotNull(page.Find("[data-palette-category='Choices']"));
        Assert.NotNull(page.Find("[data-palette-category='Field Capture']"));
        Assert.NotNull(page.Find("[data-palette-category='Structure']"));
        Assert.NotNull(page.Find("[data-preset-id='photo']"));
        Assert.NotNull(page.Find("[data-preset-id='signature']"));
        Assert.NotNull(page.Find("[data-preset-id='barcode']"));
        Assert.NotNull(page.Find("[data-preset-id='gps']"));
        Assert.NotNull(page.Find("[data-preset-id='section']"));
    }

    [Fact]
    public void Palette_ClickPresets_AddsTypedFieldsAndSelectsNewestOnCanvas()
    {
        var editor = FormBuilderTestHarness.ReadyEditor();
        using var ctx = FormBuilderTestHarness.CreateContext(editor);
        var page = FormBuilderTestHarness.OpenForm(ctx);

        page.Find("[data-preset-id='photo']").Click();
        page.Find("[data-preset-id='gps']").Click();
        page.Find("[data-preset-id='toggle']").Click();

        Assert.Equal(4, editor.Fields.Count);
        Assert.Equal("attachment", editor.Fields[1].Type);
        Assert.Equal("photo", editor.Fields[1].Appearance);
        Assert.Equal("geometry", editor.Fields[2].Type);
        Assert.Equal("gps", editor.Fields[2].Appearance);
        Assert.Equal("boolean", editor.Fields[3].Type);
        Assert.Equal("toggle", editor.Fields[3].Appearance);
        Assert.Equal("true", page.Find("[data-canvas-field-index='3']").GetAttribute("data-selected"));
        Assert.Contains("Unsaved", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void LayerFieldsTab_ListsRealSchemaColumnsAndAddsPreBoundFieldWithDomain()
    {
        var editor = FormBuilderTestHarness.ReadyEditor();
        using var ctx = FormBuilderTestHarness.CreateContext(editor, SampleLayerColumns());
        var page = FormBuilderTestHarness.OpenForm(ctx);

        page.Find("[data-palette-tab='layer']").Click();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("[data-sfb-layer-fields-list] li")), TimeSpan.FromSeconds(5));

        Assert.Equal("true", page.Find("[data-layer-column='asset_id']").GetAttribute("data-placed"));
        Assert.Equal("false", page.Find("[data-layer-column='valve_status']").GetAttribute("data-placed"));

        page.Find("[data-layer-column='valve_status'] button").Click();

        var added = Assert.Single(editor.Fields, f => f.TargetField == "valve_status");
        Assert.Equal("Valve Status", added.Label);
        Assert.Equal("choice", added.Type);
        Assert.Equal("coded", added.DomainKind);
        Assert.Contains("open=Open", added.Choices, StringComparison.Ordinal);
        Assert.Equal("true", page.Find("[data-layer-column='valve_status']").GetAttribute("data-placed"));

        page.Find("[data-sfb-add-all-layer-fields]").Click();
        var pressure = Assert.Single(editor.Fields, f => f.TargetField == "pressure_psi");
        Assert.Equal("range", pressure.DomainKind);
        Assert.Equal("0", pressure.RangeMin);
        Assert.Equal("9007199254740993", pressure.RangeMax);
    }

    [Fact]
    public void EmptyCanvas_QuickStartInspectionTemplate_CreatesSectionsAndConditionalLogic()
    {
        var editor = FormBuilderTestHarness.ReadyEditor();
        editor.Fields.Clear();
        using var ctx = FormBuilderTestHarness.CreateContext(editor);
        var page = FormBuilderTestHarness.OpenForm(ctx);

        Assert.NotNull(page.Find("[data-sfb-empty-state]"));
        page.Find("[data-sfb-quickstart='template']").Click();

        Assert.Equal(5, editor.Fields.Count);
        Assert.NotNull(page.Find("[data-sfb-section='Identification']"));
        Assert.NotNull(page.Find("[data-sfb-section='Inspection']"));
        Assert.NotNull(page.Find("[data-sfb-section='Evidence']"));
        Assert.NotEmpty(page.FindAll("[data-sfb-card-logic]"));
    }

    [Fact]
    public void CanvasActions_MoveDuplicateAndDeleteField()
    {
        var editor = FormBuilderTestHarness.ReadyEditor();
        editor.Fields.Add(new StudioFormFieldEditor
        {
            FieldId = "notes",
            Label = "Notes",
            TargetField = "notes",
            Type = "text"
        });
        using var ctx = FormBuilderTestHarness.CreateContext(editor);
        var page = FormBuilderTestHarness.OpenForm(ctx);

        page.Find("[data-canvas-field-index='0'] [data-sfb-action='move-down']").Click();
        Assert.Equal("notes", editor.Fields[0].FieldId);
        Assert.Equal("asset_id", editor.Fields[1].FieldId);

        page.Find("[data-canvas-field-index='1'] [data-sfb-action='duplicate']").Click();
        Assert.Equal(3, editor.Fields.Count);
        Assert.Equal("asset_id_copy", editor.Fields[2].FieldId);

        page.Find("[data-canvas-field-index='2'] [data-sfb-action='delete']").Click();
        Assert.Equal(2, editor.Fields.Count);
    }

    [Fact]
    public void EditorMode_SuppressesPageHeading_AndProvidesSidebarAndReadinessHooks()
    {
        var editor = FormBuilderTestHarness.ReadyEditor();
        using var ctx = FormBuilderTestHarness.CreateContext(editor);
        var page = FormBuilderTestHarness.OpenForm(ctx);

        Assert.Empty(page.FindAll(".console-page-heading-v4"));
        var root = page.Find("[data-sfb-auto-collapse-sidebar='true']");
        Assert.Equal("true", root.GetAttribute("data-sfb-sidebar-collapsed"));

        page.Find("[data-sfb-sidebar-toggle]").Click();
        Assert.Equal("false", page.Find("[data-sfb-auto-collapse-sidebar='true']").GetAttribute("data-sfb-sidebar-collapsed"));

        Assert.Empty(page.FindAll(".sfb-canvas-scroll [data-sfb-offline-bar]"));
        var popover = page.Find("[data-sfb-readiness-popover]");
        Assert.NotNull(popover.QuerySelector("[data-sfb-offline-bar]"));
        Assert.Contains("GeoServices REST replica", popover.TextContent, StringComparison.Ordinal);
        Assert.DoesNotContain("FeatureServer replica", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void FieldCard_RendersActionsInsideHeaderRow_AndTogglesRequired()
    {
        var editor = FormBuilderTestHarness.ReadyEditor();
        using var ctx = FormBuilderTestHarness.CreateContext(editor);
        var page = FormBuilderTestHarness.OpenForm(ctx);

        var cardHeader = page.Find("[data-canvas-field-index='0'] .sfb-field-card-top");
        var actions = cardHeader.QuerySelector(".sfb-field-actions");
        Assert.NotNull(actions);

        var reqBtn = page.Find("[data-canvas-field-index='0'] [data-sfb-action='toggle-required']");
        Assert.Equal("true", reqBtn.GetAttribute("aria-pressed"));
        Assert.True(editor.Fields[0].Required);

        reqBtn.Click();
        Assert.False(editor.Fields[0].Required);
        Assert.Equal("false", page.Find("[data-canvas-field-index='0'] [data-sfb-action='toggle-required']").GetAttribute("aria-pressed"));
    }

    [Fact]
    public void MobilePaneSwitcher_DefaultsToCanvas_AndSwitchesActivePane()
    {
        var editor = FormBuilderTestHarness.ReadyEditor();
        using var ctx = FormBuilderTestHarness.CreateContext(editor);
        var page = FormBuilderTestHarness.OpenForm(ctx);

        Assert.Equal("canvas", page.Find("[data-sfb-workspace]").GetAttribute("data-sfb-mobile-pane"));

        page.Find("[data-sfb-mobile-tab='fields']").Click();
        Assert.Equal("fields", page.Find("[data-sfb-workspace]").GetAttribute("data-sfb-mobile-pane"));

        page.Find("[data-sfb-mobile-tab='inspector']").Click();
        Assert.Equal("inspector", page.Find("[data-sfb-workspace]").GetAttribute("data-sfb-mobile-pane"));

        page.Find("[data-sfb-mobile-tab='fields']").Click();
        page.Find("[data-preset-id='text']").Click();
        Assert.Equal("canvas", page.Find("[data-sfb-workspace]").GetAttribute("data-sfb-mobile-pane"));
    }

    [Fact]
    public void AddingFieldWhileFieldInFirstSectionIsSelected_KeepsSingleContiguousXlsFormGroup()
    {
        var editor = FormBuilderTestHarness.ReadyEditor();
        editor.Fields.Clear();
        using var ctx = FormBuilderTestHarness.CreateContext(editor);
        var page = FormBuilderTestHarness.OpenForm(ctx);

        page.Find("[data-sfb-quickstart='template']").Click();
        page.Find("[data-canvas-field-id='asset_id']").Click();
        page.Find("[data-preset-id='barcode']").Click();
        page.Find("[data-preset-id='text']").Click();

        var (survey, _) = FormBuilderInspectHelper.BuildXlsFormPreview(editor);
        var beginGroups = survey.Where(r => r.Type == "begin_group").Select(r => r.Label).ToArray();
        Assert.Equal(["Identification", "Inspection", "Evidence"], beginGroups);

        var canvasSections = page.FindAll("[data-sfb-section]").Select(e => e.GetAttribute("data-sfb-section")).ToArray();
        Assert.Equal(beginGroups, canvasSections);
    }

    [Fact]
    public void EditorMode_ExposesOverflowMenu_AndFocusableFieldAndSectionSelectors()
    {
        var editor = FormBuilderTestHarness.ReadyEditor();
        using var ctx = FormBuilderTestHarness.CreateContext(editor);
        var page = FormBuilderTestHarness.OpenForm(ctx);

        var moreMenu = page.Find("[data-sfb-more-menu]");
        Assert.Contains("Preview", moreMenu.TextContent, StringComparison.Ordinal);
        Assert.Contains("Inspect JSON", moreMenu.TextContent, StringComparison.Ordinal);
        Assert.Contains("Validate", moreMenu.TextContent, StringComparison.Ordinal);

        Assert.NotNull(page.Find("[data-sfb-select-field='0']"));
        Assert.Equal("button", page.Find("[data-sfb-select-field='0']").TagName.ToLowerInvariant());
        Assert.NotNull(page.Find("[data-sfb-readiness-popover] [data-sfb-offline-bar]"));
    }

    [Fact]
    public void PublishedForm_DisablesTitleAndOfflineReviewCheckbox()
    {
        var editor = FormBuilderTestHarness.ReadyEditor();
        editor.Status = "published";
        using var ctx = FormBuilderTestHarness.CreateContext(editor);
        var page = FormBuilderTestHarness.OpenForm(ctx);

        Assert.True(page.Find(".sfb-title-input").HasAttribute("disabled"));
        Assert.True(page.Find("[data-sfb-offline-bar] input[type='checkbox']").HasAttribute("disabled"));
    }

    [Fact]
    public void ReviewingOfflinePolicy_DoesNotMarkDraftDirty()
    {
        var editor = FormBuilderTestHarness.ReadyEditor();
        editor.OfflinePolicyReviewed = false;
        using var ctx = FormBuilderTestHarness.CreateContext(editor);
        var page = FormBuilderTestHarness.OpenForm(ctx);

        Assert.Empty(page.FindAll("[data-sfb-dirty='true']"));
        page.Find("[data-sfb-offline-bar] input[type='checkbox']").Change(true);
        Assert.True(editor.OfflinePolicyReviewed);
        Assert.Empty(page.FindAll("[data-sfb-dirty='true']"));
    }

    [Fact]
    public void MoveFieldAcrossSectionBoundary_AdoptsTargetGroupAndKeepsContiguousSections()
    {
        var editor = FormBuilderTestHarness.ReadyEditor();
        editor.Fields.Clear();
        using var ctx = FormBuilderTestHarness.CreateContext(editor);
        var page = FormBuilderTestHarness.OpenForm(ctx);

        page.Find("[data-sfb-quickstart='template']").Click();
        page.Find("[data-canvas-field-index='1'] [data-sfb-action='move-down']").Click();

        var (survey, _) = FormBuilderInspectHelper.BuildXlsFormPreview(editor);
        var beginGroups = survey.Where(r => r.Type == "begin_group").Select(r => r.Label).ToArray();
        var canvasSections = page.FindAll("[data-sfb-section]").Select(e => e.GetAttribute("data-sfb-section")).ToArray();
        Assert.Equal(beginGroups, canvasSections);
        Assert.Equal(beginGroups.Length, beginGroups.Distinct(StringComparer.Ordinal).Count());
    }

    private static IReadOnlyList<ConsoleLayerField> SampleLayerColumns() =>
    [
        new() { Name = "asset_id", Alias = "Asset ID", Type = "esriFieldTypeString" },
        new()
        {
            Name = "valve_status",
            Alias = "Valve Status",
            Type = "esriFieldTypeString",
            DomainKind = ConsoleDomainKind.CodedValue,
            CodedValues =
            [
                new ConsoleCodedValue("open", "Open"),
                new ConsoleCodedValue("closed", "Closed"),
                new ConsoleCodedValue("inop", "Inoperable")
            ]
        },
        new()
        {
            Name = "pressure_psi",
            Alias = "Static Pressure (PSI)",
            Type = "esriFieldTypeDouble",
            DomainKind = ConsoleDomainKind.Range,
            RangeMin = "0",
            RangeMax = "9007199254740993"
        }
    ];
}

internal static class FormBuilderTestHarness
{
    public static BunitContext CreateContext(
        StudioFormEditorState editor,
        IReadOnlyList<ConsoleLayerField>? layerFields = null)
    {
        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton<IStudioFormPackageDataSource>(new StubFormDataSource(editor));
        if (layerFields is not null)
        {
            ctx.Services.AddSingleton(StubLayerFieldsProxy.Create(layerFields));
            ctx.Services.AddSingleton<IConsolePublicationNavigationSource>(new TargetLayerNavigation(editor));
            ctx.Services.AddSingleton<IHonuaConsoleContentClient>(new HonuaConsoleContentHttpClient(
                new HttpClient(new NoContentItems()), new HonuaConsoleContentClientOptions(new Uri("https://server.test"))));
        }

        return ctx;
    }

    public static IRenderedComponent<StudioFormBuilderPage> OpenForm(BunitContext ctx)
    {
        var page = ctx.Render<StudioFormBuilderPage>();
        page.WaitForAssertion(() => Assert.NotNull(FindButton(page, "Hydrant inspection")), TimeSpan.FromSeconds(5));
        FindButton(page, "Hydrant inspection").Click();
        page.WaitForAssertion(() => Assert.Contains("data-form-builder", page.Markup, StringComparison.Ordinal), TimeSpan.FromSeconds(5));
        return page;
    }

    public static IElement FindButton(IRenderedComponent<StudioFormBuilderPage> page, string label) =>
        page.FindAll("button").First(button => button.TextContent.Contains(label, StringComparison.Ordinal));

    public static StudioFormEditorState ReadyEditor()
    {
        var state = new StudioFormEditorState
        {
            FormId = "form-1",
            Version = 2,
            Title = "Hydrant inspection",
            ServiceId = "inspections",
            LayerId = 7,
            ETag = "etag-2",
            OfflineEnabled = true,
            ReplicaTransportEnabled = true,
            OfflinePolicyReviewed = true,
            LastValidation = new StudioFormValidationView(true, [])
        };
        state.Fields.Add(new StudioFormFieldEditor
        {
            FieldId = "asset_id",
            Label = "Asset ID",
            TargetField = "asset_id",
            Required = true
        });
        state.SavedSignature = StudioFormPackageMapper.ComputeContentSignature(state);
        return state;
    }

    private sealed class StubFormDataSource(StudioFormEditorState editor) : IStudioFormPackageDataSource
    {
        public Task<StudioFormWorkspace> GetWorkspaceAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new StudioFormWorkspace(
                [new StudioFormPackageListItem(editor.FormId ?? "form-1", "Hydrant inspection", editor.ServiceId, editor.LayerId, editor.Version, null, DateTimeOffset.UtcNow)],
                []));

        public Task<StudioFormEditorLoad> LoadAsync(string? formId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new StudioFormEditorLoad(editor, []));

        public Task<StudioFormEditorLoad> LoadVersionAsync(string formId, int version, CancellationToken cancellationToken = default) =>
            LoadAsync(formId, cancellationToken);

        public Task<StudioFormCommandResult> SaveDraftAsync(StudioFormEditorState state, CancellationToken cancellationToken = default)
        {
            var document = StudioFormPackageMapper.ToDocument(state);
            var roundTripped = StudioFormPackageMapper.ToEditorState(new HonuaFormPackageVersion
            {
                FormId = state.FormId ?? "form-1",
                Version = state.Version,
                Status = state.Status,
                ETag = state.ETag,
                Package = document
            });
            roundTripped.OfflinePolicyReviewed = state.OfflinePolicyReviewed;
            return Task.FromResult(new StudioFormCommandResult(true, "Saved.", roundTripped));
        }

        public Task<StudioFormCommandResult> ValidateAsync(StudioFormEditorState state, CancellationToken cancellationToken = default) =>
            Task.FromResult(new StudioFormCommandResult(true, "Valid.", state, new StudioFormValidationView(true, [])));

        public Task<StudioFormCommandResult> PublishAsync(StudioFormEditorState state, CancellationToken cancellationToken = default) =>
            Task.FromResult(new StudioFormCommandResult(true, "Published.", state));

        public Task<StudioFormCommandResult> ReopenAsync(string formId, int version, CancellationToken cancellationToken = default) =>
            Task.FromResult(new StudioFormCommandResult(true, "Reopened.", editor));

        public Task<StudioFormOfflinePolicyView> GetOfflinePolicyAsync(string formId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new StudioFormOfflinePolicyView(true, ["feature-server-replica"]));
    }

    private sealed class NoContentItems : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    private sealed class TargetLayerNavigation(StudioFormEditorState editor) : IConsolePublicationNavigationSource
    {
        public Task<OperateSectionResult<HonuaAdminServicePage>> ReadServicesAsync(HonuaAdminCatalogQuery query, CancellationToken cancellationToken) =>
            Task.FromResult(OperateSectionResult<HonuaAdminServicePage>.Allowed(new HonuaAdminServicePage
            {
                Items = [new Honua.Sdk.Admin.Models.ServiceSummary { ServiceName = editor.ServiceId }],
                Page = query.Page,
                PageSize = query.PageSize,
                Total = 1
            }));

        public Task<OperateSectionResult<IReadOnlyList<string>>> ReadConnectionsAsync(CancellationToken cancellationToken) =>
            Task.FromResult(OperateSectionResult<IReadOnlyList<string>>.Allowed(["connection"]));

        public Task<OperateSectionResult<IReadOnlyList<ConsolePublicationLayer>>> ReadLayersAsync(
            string serviceName, IReadOnlyList<string> connectionKeys, CancellationToken cancellationToken) =>
            Task.FromResult(OperateSectionResult<IReadOnlyList<ConsolePublicationLayer>>.Allowed(
                [new("connection-layer-52", "Hydrants", "Point") { StorageLayerId = 52, ServiceLayerIndex = new(editor.LayerId) }]));
    }

    internal class StubLayerFieldsProxy : DispatchProxy
    {
        private IReadOnlyList<ConsoleLayerField> _fields = [];

        public static IConsoleLayerFieldsOperation Create(IReadOnlyList<ConsoleLayerField> fields)
        {
            var proxy = Create<IConsoleLayerFieldsOperation, StubLayerFieldsProxy>();
            ((StubLayerFieldsProxy)(object)proxy)._fields = fields;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == nameof(IConsoleLayerFieldsOperation.GetFieldsAsync))
            {
                var layerId = args is { Length: > 0 } && args[0] is int id ? id : 0;
                return Task.FromResult(new ConsoleLayerFields { Bound = true, LayerId = layerId, Fields = _fields });
            }

            return Task.FromResult(new ConsoleSetDomainResult { Succeeded = true, State = "Updated" });
        }
    }
}
