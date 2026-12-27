using System.Net;
using System.Text.Json;
using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Components.Operate;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Tests;

public sealed class LayerFieldsAndFilterPanelTests
{
    private const int LayerId = 42;

    [Fact]
    public void Filter_FieldChipsInsertNamesAndTrackUnsavedCount()
    {
        var fieldsOp = new FakeFieldsOperation(SampleFields());
        var filterOp = new FakeFilterOperation();
        var unsavedHistory = new List<int>();

        using var ctx = CreateContext(fieldsOp, filterOp);
        var panel = ctx.Render<LayerFieldsAndFilterPanel>(p => p
            .Add(c => c.LayerId, LayerId)
            .Add(c => c.LayerName, "Parcels")
            .Add(c => c.UnsavedCountChanged, count => unsavedHistory.Add(count)));

        panel.WaitForAssertion(() => Assert.Equal(3, panel.FindAll("[data-filter-field-chip]").Count));

        panel.Find("[data-filter-field-chip='status']").Click();
        Assert.Equal("status", panel.Find("[data-filter-expression]").GetAttribute("value"));
        Assert.Equal(1, unsavedHistory[^1]);

        panel.Find("[data-filter-expression]").Input("status = 'active' AND");
        panel.Find("[data-filter-field-chip='area_sqm']").Click();
        Assert.Equal("status = 'active' AND area_sqm", panel.Find("[data-filter-expression]").GetAttribute("value"));

        panel.Find("[data-filter-language]").Change("cql2-text");
        Assert.Equal(2, unsavedHistory[^1]);

        panel.Find("[data-filter-save]").Click();

        Assert.Equal(("status = 'active' AND area_sqm", "cql2-text"), filterOp.LastSave);
        Assert.Equal(0, unsavedHistory[^1]);
        Assert.Contains("Saved", panel.Find("[data-filter-result]").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Filter_ClearRequiresConfirmationBeforeClearing()
    {
        var fieldsOp = new FakeFieldsOperation(SampleFields());
        var filterOp = new FakeFilterOperation { SavedExpression = "status = 'active'" };

        using var ctx = CreateContext(fieldsOp, filterOp);
        var panel = ctx.Render<LayerFieldsAndFilterPanel>(p => p.Add(c => c.LayerId, LayerId));

        panel.WaitForAssertion(() => Assert.False(panel.Find("[data-filter-clear]").HasAttribute("disabled")));

        panel.Find("[data-filter-clear]").Click();
        Assert.Equal(0, filterOp.ClearCalls);

        panel.Find("[data-console-confirm-accept]").Click();
        panel.WaitForAssertion(() => Assert.Equal(1, filterOp.ClearCalls));
        Assert.Equal(string.Empty, panel.Find("[data-filter-expression]").GetAttribute("value"));
        Assert.True(panel.Find("[data-filter-clear]").HasAttribute("disabled"));
    }

    [Fact]
    public void FieldsTable_ShowsVisibleAsTheInverseOfHiddenWithOnlyABatchSave()
    {
        using var ctx = CreateContext(new FakeFieldsOperation(SampleFields()));
        var panel = RenderFieldsTable(ctx, _ => { });

        Assert.Empty(panel.FindAll("[data-field-save]"));
        Assert.True(panel.Find("[data-fields-save-all]").HasAttribute("disabled"));
        var statusVisible = panel.Find("[data-field-name='status'] [data-field-visible]");
        var internalVisible = panel.Find("[data-field-name='internal_id'] [data-field-visible]");
        Assert.True(statusVisible.HasAttribute("checked"));
        Assert.Equal("false", statusVisible.GetAttribute("data-field-hidden"));
        Assert.False(internalVisible.HasAttribute("checked"));
        Assert.Equal("true", internalVisible.GetAttribute("data-field-hidden"));
    }

    [Fact]
    public void FieldsTable_BatchSaveSendsEveryDirtyFieldInOneCallAndRereads()
    {
        var fieldsOp = new FakeFieldsOperation(SampleFields());
        var unsaved = 0;
        using var ctx = CreateContext(fieldsOp);
        var panel = RenderFieldsTable(ctx, count => unsaved = count);

        panel.Find("[data-field-name='status'] [data-field-alias]").Input("Parcel Status");
        panel.Find("[data-field-name='status'] [data-field-visible]").Change(false);
        panel.Find("[data-field-name='internal_id'] [data-field-visible]").Change(true);
        Assert.Equal(3, unsaved);
        Assert.Equal(2, panel.FindAll("[data-field-dirty-indicator]").Count);
        Assert.Contains("(2)", panel.Find("[data-fields-save-all]").TextContent, StringComparison.Ordinal);

        panel.Find("[data-fields-save-all]").Click();

        panel.WaitForAssertion(() => Assert.Single(fieldsOp.BatchUpdates));
        var batch = fieldsOp.BatchUpdates[0];
        Assert.Equal(2, batch.Count);
        Assert.Contains(batch, c => c is { FieldName: "status", Alias: "Parcel Status", Hidden: true });
        Assert.Contains(batch, c => c is { FieldName: "internal_id", Hidden: false });
        Assert.Equal(0, unsaved);
        Assert.Empty(panel.FindAll("[data-field-dirty-indicator]"));
        Assert.Equal("true", panel.Find("[data-field-name='status'] [data-field-visible]").GetAttribute("data-field-hidden"));
        Assert.Equal("false", panel.Find("[data-field-name='internal_id'] [data-field-visible]").GetAttribute("data-field-hidden"));
    }

    [Fact]
    public void FieldsTable_ResetRestoresServerValuesAndClearsDirtyCount()
    {
        var unsaved = 0;
        using var ctx = CreateContext(new FakeFieldsOperation(SampleFields()));
        var panel = RenderFieldsTable(ctx, count => unsaved = count);

        panel.Find("[data-field-name='status'] [data-field-alias]").Input("Temporary Alias");
        Assert.Equal(1, unsaved);

        panel.Find("[data-fields-reset]").Click();
        Assert.Equal(0, unsaved);
        Assert.Equal("Status", panel.Find("[data-field-name='status'] [data-field-alias]").GetAttribute("value"));
        Assert.Empty(panel.FindAll("[data-field-dirty-indicator]"));
    }

    [Fact]
    public void DomainModal_PrePopulatesCodedValuesAndSavesStructuredRowsWithFriendlyPolicies()
    {
        var fieldsOp = new FakeFieldsOperation(SampleFields());

        using var ctx = CreateContext(fieldsOp);
        var panel = ctx.Render<LayerFieldsAndFilterPanel>(p => p.Add(c => c.LayerId, LayerId));

        panel.WaitForAssertion(() =>
            Assert.Contains("Coded value (2)", panel.Find("[data-field-domain-edit='status']").TextContent, StringComparison.Ordinal));

        panel.Find("[data-field-domain-edit='status']").Click();
        Assert.Single(panel.FindAll("[data-domain-modal]"));
        Assert.Equal(2, panel.FindAll("[data-coded-row]").Count);
        Assert.Equal("status_codes", panel.Find("[data-domain-name]").GetAttribute("value"));
        Assert.Equal("1", panel.Find("[data-domain-default-value]").GetAttribute("value"));

        EditStatusCodedValuesAndPolicies(panel);
        panel.Find("[data-domain-save]").Click();

        panel.WaitForAssertion(() => Assert.Single(fieldsOp.DomainUpdates));
        AssertStatusDomainKeepsDefaultValue(fieldsOp.DomainUpdates[0]);
        Assert.Empty(panel.FindAll("[data-domain-modal]"));
        Assert.Contains("Updated", panel.Find("[data-domain-result]").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void DomainModal_RangeValidationRejectsMinGreaterThanMaxBeforeSaving()
    {
        var fieldsOp = new FakeFieldsOperation(SampleFields());

        using var ctx = CreateContext(fieldsOp);
        var panel = ctx.Render<LayerFieldsAndFilterPanel>(p => p.Add(c => c.LayerId, LayerId));

        panel.WaitForAssertion(() => Assert.NotEmpty(panel.FindAll("[data-field-domain-edit='area_sqm']")));

        panel.Find("[data-field-domain-edit='area_sqm']").Click();
        panel.Find("[data-domain-type]").Change(ConsoleDomainKind.Range.ToString());
        panel.Find("[data-domain-name]").Input("area_bounds");
        panel.Find("[data-domain-range-min]").Change("500");
        panel.Find("[data-domain-range-max]").Change("10");
        panel.Find("[data-domain-save]").Click();

        Assert.Empty(fieldsOp.DomainUpdates);
        Assert.Contains("less than or equal", panel.Find("[data-domain-validation-error]").TextContent, StringComparison.OrdinalIgnoreCase);

        // Fix bounds and save.
        panel.Find("[data-domain-range-min]").Change("0");
        panel.Find("[data-domain-range-max]").Change("500");
        panel.Find("[data-domain-merge-policy]").Change("esriMPTSumValues");
        panel.Find("[data-domain-split-policy]").Change("esriSPTGeometryRatio");
        panel.Find("[data-domain-save]").Click();

        panel.WaitForAssertion(() => Assert.Single(fieldsOp.DomainUpdates));
        var authoring = fieldsOp.DomainUpdates[0];
        Assert.Equal(ConsoleDomainKind.Range, authoring.Kind);
        Assert.Equal("0", authoring.RangeMin);
        Assert.Equal("500", authoring.RangeMax);
        Assert.Equal("esriMPTSumValues", authoring.MergePolicy);
        Assert.Equal("esriSPTGeometryRatio", authoring.SplitPolicy);
        Assert.Contains("Range (0–500)", panel.Find("[data-field-domain-edit='area_sqm']").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void SyncSchema_ShowsUnsupportedWarningGracefullyWhenServerLacksEndpoint()
    {
        var fieldsOp = new FakeFieldsOperation(SampleFields())
        {
            SyncResult = ConsoleSyncSchemaResult.NotSupported("This Honua server does not expose schema sync yet (HTTP 404)."),
        };

        using var ctx = CreateContext(fieldsOp);
        var panel = ctx.Render<LayerFieldsAndFilterPanel>(p => p.Add(c => c.LayerId, LayerId));

        panel.WaitForAssertion(() => Assert.NotEmpty(panel.FindAll("[data-fields-sync]")));
        panel.Find("[data-fields-sync]").Click();

        var banner = panel.Find("[data-fields-sync-result]");
        Assert.Contains("Unsupported", banner.TextContent, StringComparison.Ordinal);
        Assert.Contains("HTTP 404", banner.TextContent, StringComparison.Ordinal);
        Assert.Contains("console-state-warning", banner.GetAttribute("class") ?? string.Empty, StringComparison.Ordinal);
    }

    [Fact]
    public void SyncSchema_ReloadsFieldsOnSuccess()
    {
        var fieldsOp = new FakeFieldsOperation(SampleFields())
        {
            SyncResult = new ConsoleSyncSchemaResult
            {
                Succeeded = true,
                State = "Synced",
                Detail = "Table schema synced: 1 added (owner_name).",
                AddedFields = ["owner_name"],
                TotalFieldCount = 4,
            },
            AddFieldOnSync = new ConsoleLayerField { Name = "owner_name", Type = "esriFieldTypeString" },
        };

        using var ctx = CreateContext(fieldsOp);
        var panel = ctx.Render<LayerFieldsAndFilterPanel>(p => p.Add(c => c.LayerId, LayerId));

        panel.WaitForAssertion(() => Assert.Equal(3, panel.FindAll("[data-field-row]").Count));
        panel.Find("[data-fields-sync]").Click();

        panel.WaitForAssertion(() => Assert.Equal(4, panel.FindAll("[data-field-row]").Count));
        Assert.Contains("owner_name", panel.Find("[data-fields-sync-result]").TextContent, StringComparison.Ordinal);
    }

    private static IRenderedComponent<LayerFieldsAndFilterPanel> RenderFieldsTable(BunitContext ctx, Action<int> unsavedCountChanged)
    {
        var panel = ctx.Render<LayerFieldsAndFilterPanel>(p => p
            .Add(c => c.LayerId, LayerId)
            .Add(c => c.UnsavedCountChanged, unsavedCountChanged));
        panel.WaitForAssertion(() => Assert.Equal(3, panel.FindAll("[data-field-row]").Count));
        return panel;
    }

    private static void EditStatusCodedValuesAndPolicies(IRenderedComponent<LayerFieldsAndFilterPanel> panel)
    {
        panel.Find("[data-coded-add]").Click();
        Assert.Equal(3, panel.FindAll("[data-coded-row]").Count);
        panel.FindAll("[data-coded-row]")[2].QuerySelector("[data-coded-code]")!.Input("3");
        panel.FindAll("[data-coded-row]")[2].QuerySelector("[data-coded-label]")!.Input("Archived");
        panel.FindAll("[data-coded-row]")[1].QuerySelector("[data-coded-remove]")!.Click();
        Assert.Equal(2, panel.FindAll("[data-coded-row]").Count);
        panel.Find("[data-domain-merge-policy]").Change("esriMPTDefaultValue");
        panel.Find("[data-domain-split-policy]").Change("esriSPTDuplicate");
    }

    private static void AssertStatusDomainKeepsDefaultValue(ConsoleDomainAuthoring authoring)
    {
        Assert.Equal("status", authoring.FieldName);
        Assert.Equal(ConsoleDomainKind.CodedValue, authoring.Kind);
        Assert.Equal("status_codes", authoring.DomainName);
        Assert.Equal("esriMPTDefaultValue", authoring.MergePolicy);
        Assert.Equal("esriSPTDuplicate", authoring.SplitPolicy);
        Assert.Equal(ConsoleDefaultValueIntent.Unchanged, authoring.DefaultValueIntent);
        Assert.Equal<ConsoleCodedValue>(
            [new ConsoleCodedValue("1", "Active"), new ConsoleCodedValue("3", "Archived")],
            authoring.CodedValues);
    }

    private static BunitContext CreateContext(
        IConsoleLayerFieldsOperation fieldsOp,
        IConsoleLayerFilterOperation? filterOp = null)
    {
        var ctx = new BunitContext();
        ctx.JSInterop.SetupModule("./_content/Honua.Console.Shell/console-confirm-dialog.js").Mode = JSRuntimeMode.Loose;
        ctx.JSInterop.SetupModule("./_content/Honua.Console.Shell/console-overlay-focus.js").Mode = JSRuntimeMode.Loose;
        ctx.Services.AddScoped<IConsoleNotificationService, ConsoleNotificationService>();
        ctx.Services.AddSingleton(fieldsOp);
        if (filterOp is not null)
        {
            ctx.Services.AddSingleton(filterOp);
        }

        return ctx;
    }

    private static ConsoleLayerFields SampleFields() => new()
    {
        Bound = true,
        LayerId = LayerId,
        Fields =
        [
            new ConsoleLayerField
            {
                Name = "status",
                Type = "esriFieldTypeInteger",
                Alias = "Status",
                DomainName = "status_codes",
                DomainKind = ConsoleDomainKind.CodedValue,
                CodedValues = [new ConsoleCodedValue("1", "Active"), new ConsoleCodedValue("2", "Inactive")],
                DefaultValueText = "1",
                Hidden = false,
            },
            new ConsoleLayerField
            {
                Name = "area_sqm",
                Type = "esriFieldTypeDouble",
                Alias = "Area",
                Hidden = false,
            },
            new ConsoleLayerField
            {
                Name = "internal_id",
                Type = "esriFieldTypeString",
                Alias = null,
                Hidden = true,
            },
        ],
    };
}
