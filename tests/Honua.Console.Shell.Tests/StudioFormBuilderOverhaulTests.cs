using AngleSharp.Dom;
using Bunit;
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
        using var ctx = CreateContext(ReadyEditor());

        var page = OpenForm(ctx);

        Assert.NotNull(page.Find("[data-sfb-topbar]"));
        Assert.NotNull(page.Find("[data-sfb-palette]"));
        Assert.NotNull(page.Find("[data-sfb-canvas]"));
        Assert.NotNull(page.Find("[data-sfb-inspector]"));

        // All 4 Field Type categories are present.
        Assert.NotNull(page.Find("[data-palette-category='Basic']"));
        Assert.NotNull(page.Find("[data-palette-category='Choices']"));
        Assert.NotNull(page.Find("[data-palette-category='Field Capture']"));
        Assert.NotNull(page.Find("[data-palette-category='Structure']"));

        // GIS-specific capture presets are present.
        Assert.NotNull(page.Find("[data-preset-id='photo']"));
        Assert.NotNull(page.Find("[data-preset-id='signature']"));
        Assert.NotNull(page.Find("[data-preset-id='barcode']"));
        Assert.NotNull(page.Find("[data-preset-id='gps']"));
        Assert.NotNull(page.Find("[data-preset-id='section']"));
    }

    [Fact]
    public void Palette_ClickPresets_AddsTypedFieldsAndSelectsNewestOnCanvas()
    {
        var editor = ReadyEditor();
        using var ctx = CreateContext(editor);
        var page = OpenForm(ctx);

        page.Find("[data-preset-id='photo']").Click();
        page.Find("[data-preset-id='gps']").Click();
        page.Find("[data-preset-id='toggle']").Click();

        Assert.Equal(4, editor.Fields.Count);
        Assert.Equal("attachment", editor.Fields[1].Type);
        Assert.Equal("photo", editor.Fields[1].Appearance);
        Assert.Equal("geometry", editor.Fields[2].Type);
        Assert.Equal("gps", editor.Fields[2].Appearance);
        Assert.Equal("choice", editor.Fields[3].Type);
        Assert.Equal("toggle", editor.Fields[3].Appearance);

        var selectedCard = page.Find("[data-canvas-field-index='3']");
        Assert.Equal("true", selectedCard.GetAttribute("data-selected"));
        Assert.Contains("Unsaved", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void LayerFieldsTab_ListsRealSchemaColumnsAndAddsPreBoundFieldWithDomain()
    {
        var editor = ReadyEditor();
        var layerFields = new FakeLayerFieldsOperation(
        [
            new ConsoleLayerField
            {
                Name = "asset_id",
                Alias = "Asset ID",
                Type = "esriFieldTypeString"
            },
            new ConsoleLayerField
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
            new ConsoleLayerField
            {
                Name = "pressure_psi",
                Alias = "Static Pressure (PSI)",
                Type = "esriFieldTypeDouble",
                DomainKind = ConsoleDomainKind.Range,
                RangeMin = 0,
                RangeMax = 250
            }
        ]);

        using var ctx = CreateContext(editor, layerFields);
        var page = OpenForm(ctx);

        page.Find("[data-palette-tab='layer']").Click();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("[data-sfb-layer-fields-list] li")), TimeSpan.FromSeconds(5));

        // asset_id is already placed; valve_status is not yet placed.
        Assert.Equal("true", page.Find("[data-layer-column='asset_id']").GetAttribute("data-placed"));
        Assert.Equal("false", page.Find("[data-layer-column='valve_status']").GetAttribute("data-placed"));

        // Click valve_status -> pre-bound choice field with coded domain added & marked placed.
        page.Find("[data-layer-column='valve_status'] button").Click();

        var added = Assert.Single(editor.Fields, f => f.TargetField == "valve_status");
        Assert.Equal("Valve Status", added.Label);
        Assert.Equal("choice", added.Type);
        Assert.Equal("coded", added.DomainKind);
        Assert.Contains("open=Open", added.Choices, StringComparison.Ordinal);
        Assert.Contains("inop=Inoperable", added.Choices, StringComparison.Ordinal);
        Assert.Equal("true", page.Find("[data-layer-column='valve_status']").GetAttribute("data-placed"));

        // Click "Add all unplaced columns" -> adds pressure_psi with numeric range domain.
        page.Find("[data-sfb-add-all-layer-fields]").Click();
        var pressure = Assert.Single(editor.Fields, f => f.TargetField == "pressure_psi");
        Assert.Equal("number", pressure.Type);
        Assert.Equal("range", pressure.DomainKind);
        Assert.Equal("0", pressure.RangeMin);
        Assert.Equal("250", pressure.RangeMax);
    }

    [Fact]
    public void EmptyCanvas_QuickStartInspectionTemplate_CreatesSectionsAndConditionalLogic()
    {
        var editor = ReadyEditor();
        editor.Fields.Clear();
        using var ctx = CreateContext(editor);
        var page = OpenForm(ctx);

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
        var editor = ReadyEditor();
        editor.Fields.Add(new StudioFormFieldEditor
        {
            FieldId = "notes",
            Label = "Notes",
            TargetField = "notes",
            Type = "text"
        });
        using var ctx = CreateContext(editor);
        var page = OpenForm(ctx);

        // Move field 0 down
        page.Find("[data-canvas-field-index='0'] [data-sfb-action='move-down']").Click();
        Assert.Equal("notes", editor.Fields[0].FieldId);
        Assert.Equal("asset_id", editor.Fields[1].FieldId);

        // Duplicate field 1
        page.Find("[data-canvas-field-index='1'] [data-sfb-action='duplicate']").Click();
        Assert.Equal(3, editor.Fields.Count);
        Assert.Equal("asset_id_copy", editor.Fields[2].FieldId);

        // Delete field 2
        page.Find("[data-canvas-field-index='2'] [data-sfb-action='delete']").Click();
        Assert.Equal(2, editor.Fields.Count);
    }

    [Fact]
    public void Inspector_DynamicDefaultsRegexPresetsAndVisualVisibilityRule_CompileCleanlyToDocument()
    {
        var editor = ReadyEditor();
        editor.Fields.Add(new StudioFormFieldEditor
        {
            FieldId = "condition",
            Label = "Condition",
            Type = "choice",
            DomainKind = "coded",
            Choices = "good=Good\ncritical=Critical"
        });
        using var ctx = CreateContext(editor);
        var page = OpenForm(ctx);

        // Field 0 (asset_id) is selected on Basics tab -> edit hint & apply @current_user default token.
        page.Find("[data-sfb-prop='hint']").Change("Scan the hydrant collar tag");
        page.Find("[data-sfb-default-token='@current_user']").Click();

        Assert.Equal("Scan the hydrant collar tag", editor.Fields[0].Hint);
        Assert.Equal("@current_user", editor.Fields[0].DefaultValue);

        // Switch to Logic tab -> apply Parcel regex preset + visual conditional visibility rule.
        page.Find("[data-inspector-tab='logic']").Click();
        page.Find("[data-sfb-prop='validationType']").Change("regex");
        page.Find("[data-sfb-regex-preset='parcel']").Click();

        page.Find("[data-sfb-logic-field]").Change("condition");
        page.Find("[data-sfb-logic-operator]").Change("equals");
        page.Find("[data-sfb-logic-value]").Change("critical");

        Assert.Equal("condition", editor.Fields[0].VisibilityDependsOn);
        Assert.Equal("equals", editor.Fields[0].VisibilityOperator);
        Assert.Equal("critical", editor.Fields[0].VisibilityValue);
        Assert.Contains("If Condition = \"critical\"", page.Find("[data-sfb-logic-summary]").TextContent, StringComparison.Ordinal);

        // Compiles cleanly to honua.form-package.v1 document.
        var document = StudioFormPackageMapper.ToDocument(editor);
        var mappedField = document.Fields.Single(f => f.FieldId == "asset_id");
        Assert.Equal("Scan the hydrant collar tag", mappedField.Hint);
        Assert.Equal("@current_user", mappedField.DefaultValue?.GetString());
        Assert.Equal("condition", mappedField.Visibility?.DependsOnFieldId);
        Assert.Equal("critical", mappedField.Visibility?.Value?.GetString());
        Assert.Contains(mappedField.Validation, r => r.Type == "regex");
    }

    [Fact]
    public void Inspector_StructuredChoicesEditor_AddsReordersAndSyncsFromLayerDomain()
    {
        var editor = ReadyEditor();
        editor.Fields[0].Type = "choice";
        editor.Fields[0].DomainKind = "coded";
        editor.Fields[0].Choices = "a=Alpha";
        editor.Fields[0].TargetField = "status_code";

        var layerFields = new FakeLayerFieldsOperation(
        [
            new ConsoleLayerField
            {
                Name = "status_code",
                Alias = "Status",
                Type = "esriFieldTypeString",
                DomainKind = ConsoleDomainKind.CodedValue,
                CodedValues =
                [
                    new ConsoleCodedValue("ok", "Operational"),
                    new ConsoleCodedValue("oob", "Out of Service")
                ]
            }
        ]);

        using var ctx = CreateContext(editor, layerFields);
        var page = OpenForm(ctx);

        page.Find("[data-inspector-tab='choices']").Click();
        Assert.Single(page.FindAll("[data-sfb-choice-row]"));

        // Add option row
        page.Find("[data-sfb-add-choice]").Click();
        Assert.Equal(2, page.FindAll("[data-sfb-choice-row]").Count);
        Assert.Contains("option_2=Option 2", editor.Fields[0].Choices, StringComparison.Ordinal);

        // Sync from Layer Domain
        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-sfb-sync-domain]")), TimeSpan.FromSeconds(5));
        page.Find("[data-sfb-sync-domain]").Click();
        Assert.Equal("ok=Operational\noob=Out of Service", editor.Fields[0].Choices);
    }

    [Fact]
    public void PreviewModal_EvaluatesConditionalVisibilityLiveAndValidatesVisibleRequiredFields()
    {
        var editor = ReadyEditor();
        editor.Fields.Clear();
        editor.Fields.Add(new StudioFormFieldEditor
        {
            FieldId = "condition",
            Label = "Condition",
            Type = "choice",
            Appearance = "dropdown",
            DomainKind = "coded",
            Choices = "good=Good\ndamaged=Damaged",
            Required = true
        });
        editor.Fields.Add(new StudioFormFieldEditor
        {
            FieldId = "damage_notes",
            Label = "Damage details",
            Type = "text",
            Required = true,
            VisibilityDependsOn = "condition",
            VisibilityOperator = "equals",
            VisibilityValue = "damaged"
        });
        editor.Fields.Add(new StudioFormFieldEditor
        {
            FieldId = "collector",
            Label = "Collector",
            Type = "text",
            DefaultValue = "@current_user"
        });

        using var ctx = CreateContext(editor);
        var page = OpenForm(ctx);

        page.Find("[data-sfb-open-preview]").Click();
        Assert.NotNull(page.Find("[data-sfb-preview-modal]"));
        Assert.Equal("mobile", page.Find("[data-preview-frame]").GetAttribute("data-preview-frame"));

        // Switch to Desktop device frame
        page.Find("[data-preview-device='desktop']").Click();
        Assert.Equal("desktop", page.Find("[data-preview-frame]").GetAttribute("data-preview-frame"));

        // Dynamic default resolved
        Assert.Equal("field.inspector@honua.io", page.Find("#pv-collector").GetAttribute("value"));

        // Conditional field is initially hidden because condition != damaged
        Assert.Empty(page.FindAll("[data-preview-field='damage_notes']"));
        Assert.Equal("1", page.Find("[data-preview-hidden-count]").GetAttribute("data-preview-hidden-count"));

        // Select "good" -> damage_notes stays hidden -> Test Submit passes!
        page.Find("#pv-condition").Change("good");
        page.Find("[data-preview-submit]").Click();
        Assert.Contains("Validation passed", page.Find("[data-preview-submit-result]").TextContent, StringComparison.Ordinal);

        // Select "damaged" -> damage_notes appears -> Test Submit flags required Damage details!
        page.Find("#pv-condition").Change("damaged");
        Assert.NotEmpty(page.FindAll("[data-preview-field='damage_notes']"));
        page.Find("[data-preview-submit]").Click();
        Assert.Contains("Damage details is required.", page.Find("[data-preview-submit-result]").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void InspectModal_ShowsFormPackageJsonAndXlsFormPreview()
    {
        var editor = ReadyEditor();
        editor.Fields[0].Group = "Identification";
        using var ctx = CreateContext(editor);
        var page = OpenForm(ctx);

        page.Find("[data-sfb-open-inspect]").Click();
        var json = page.Find("[data-sfb-inspect-json]").TextContent;
        Assert.Contains("\"schemaVersion\": \"honua.form-package.v1\"", json, StringComparison.Ordinal);
        Assert.Contains("\"fieldId\": \"asset_id\"", json, StringComparison.Ordinal);

        page.Find("[data-inspect-tab='xlsform']").Click();
        var xls = page.Find("[data-sfb-inspect-xlsform]").TextContent;
        Assert.Contains("begin_group", xls, StringComparison.Ordinal);
        Assert.Contains("Identification", xls, StringComparison.Ordinal);
        Assert.Contains("asset_id", xls, StringComparison.Ordinal);
    }

    [Fact]
    public void SectionInspector_RenamesSectionAndPersistsSectionDescription()
    {
        var editor = ReadyEditor();
        editor.Fields[0].Group = "General";
        using var ctx = CreateContext(editor);
        var page = OpenForm(ctx);

        // Click section header on canvas
        page.Find("[data-sfb-section='General'] .sfb-section-header").Click();
        Assert.NotNull(page.Find("[data-sfb-section-inspector]"));

        page.Find("[data-sfb-section-title]").Change("Asset Identity");
        page.Find("[data-sfb-section-desc]").Change("Core asset metadata collected at arrival.");

        Assert.Equal("Asset Identity", editor.Fields[0].Group);
        var document = StudioFormPackageMapper.ToDocument(editor);
        var section = Assert.Single(document.Sections);
        Assert.Equal("Asset Identity", section.Label);
        Assert.Equal("Core asset metadata collected at arrival.", section.Description);
    }

    private static BunitContext CreateContext(
        StudioFormEditorState editor,
        IConsoleLayerFieldsOperation? layerFields = null)
    {
        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton<IStudioFormPackageDataSource>(new FakeFormDataSource(editor));
        if (layerFields is not null)
        {
            ctx.Services.AddSingleton(layerFields);
        }

        return ctx;
    }

    private static IRenderedComponent<StudioFormBuilderPage> OpenForm(BunitContext ctx)
    {
        var page = ctx.Render<StudioFormBuilderPage>();
        page.WaitForAssertion(() => Assert.NotNull(FindButton(page, "Hydrant inspection")), TimeSpan.FromSeconds(5));
        FindButton(page, "Hydrant inspection").Click();
        page.WaitForAssertion(() => Assert.Contains("data-form-builder", page.Markup, StringComparison.Ordinal), TimeSpan.FromSeconds(5));
        return page;
    }

    private static IElement FindButton(IRenderedComponent<StudioFormBuilderPage> page, string label) =>
        page.FindAll("button").First(button => button.TextContent.Contains(label, StringComparison.Ordinal));

    private static StudioFormEditorState ReadyEditor()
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

    private sealed class FakeFormDataSource(StudioFormEditorState editor) : IStudioFormPackageDataSource
    {
        public Task<StudioFormWorkspace> GetWorkspaceAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new StudioFormWorkspace(
                [new StudioFormPackageListItem(editor.FormId ?? "form-1", "Hydrant inspection", editor.ServiceId, editor.LayerId, editor.Version, null, DateTimeOffset.UtcNow)],
                []));

        public Task<StudioFormEditorLoad> LoadAsync(string? formId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new StudioFormEditorLoad(editor, []));

        public Task<StudioFormCommandResult> SaveDraftAsync(StudioFormEditorState state, CancellationToken cancellationToken = default)
        {
            state.SavedSignature = StudioFormPackageMapper.ComputeContentSignature(state);
            return Task.FromResult(new StudioFormCommandResult(true, "Saved.", state));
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

    private sealed class FakeLayerFieldsOperation(IReadOnlyList<ConsoleLayerField> fields) : IConsoleLayerFieldsOperation
    {
        public Task<ConsoleLayerFields> GetFieldsAsync(int layerId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ConsoleLayerFields { Bound = true, LayerId = layerId, Fields = fields });

        public Task<ConsoleSetDomainResult> SetCodedValueDomainAsync(
            int layerId,
            string fieldName,
            string domainName,
            IReadOnlyList<ConsoleCodedValue> codedValues,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new ConsoleSetDomainResult { Succeeded = true, State = "Updated" });

        public Task<ConsoleSetDomainResult> SetFieldConfigurationAsync(
            int layerId,
            string fieldName,
            string? alias,
            bool hidden,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new ConsoleSetDomainResult { Succeeded = true, State = "Updated" });
    }
}
