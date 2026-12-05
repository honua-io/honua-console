using Bunit;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed class OperateLayerFieldDraftTests
{
    [Theory]
    [InlineData(false, SaveOperation.Field)]
    [InlineData(false, SaveOperation.Domain)]
    [InlineData(true, SaveOperation.Field)]
    [InlineData(true, SaveOperation.Domain)]
    public async Task SuccessfulSavePreservesEditsMadeDuringWrite(bool enabled, SaveOperation operation)
    {
        var fields = new DraftFields { DelayWrite = true };
        using var context = CreateContext(fields, enabled);
        var harness = DraftPageHarness.Render(context, new ConsoleV4Options { Enabled = enabled });
        harness.Page.Find("[data-field-alias]").Change("Submitted alias");
        var save = harness.StartSave(operation);
        harness.Page.WaitForAssertion(() => Assert.Equal(1, fields.Writes));
        harness.Page.Find("[data-field-alias]").Change("Newer alias");
        harness.MarkHidden();

        await harness.Page.InvokeAsync(() => fields.WriteGate.SetResult(Success()));
        await save;

        harness.AssertDraft("Newer alias", FieldVisibility.Hidden);
        Assert.Equal(enabled ? 2 : 0, ChangedFields(context));
        if (operation == SaveOperation.Field) Assert.Equal(("first_field", "Submitted alias", false), fields.Submitted);
    }

    [Theory]
    [InlineData(false, SaveOperation.Field)]
    [InlineData(false, SaveOperation.Domain)]
    [InlineData(true, SaveOperation.Field)]
    [InlineData(true, SaveOperation.Domain)]
    public async Task SuccessfulSavePreservesEditsMadeDuringReadBack(bool enabled, SaveOperation operation)
    {
        var fields = new DraftFields { DelayReadBack = true };
        using var context = CreateContext(fields, enabled);
        var harness = DraftPageHarness.Render(context, new ConsoleV4Options { Enabled = enabled });
        harness.Page.Find("[data-field-alias]").Change("Submitted alias");
        var save = harness.StartSave(operation);
        harness.Page.WaitForAssertion(() => Assert.Equal(2, fields.Reads));
        harness.Page.Find("[data-field-alias]").Change("Read-back draft");
        harness.MarkHidden();

        await harness.Page.InvokeAsync(() => fields.ReadGate.SetResult(fields.Current));
        await save;

        harness.AssertDraft("Read-back draft", FieldVisibility.Hidden);
        Assert.Equal(enabled ? 2 : 0, ChangedFields(context));
    }

    [Theory]
    [InlineData(false, SaveOperation.Field)]
    [InlineData(false, SaveOperation.Domain)]
    [InlineData(true, SaveOperation.Domain)]
    public void SuccessfulSavePreservesAnotherFieldsDraft(bool enabled, SaveOperation operation)
    {
        var fields = new DraftFields();
        using var context = CreateContext(fields, enabled);
        var harness = DraftPageHarness.Render(context, new ConsoleV4Options { Enabled = enabled });
        harness.EditOtherField("Other draft");

        if (operation == SaveOperation.Domain)
        {
            harness.SaveFirstFieldDomain();
        }
        else
        {
            harness.Page.Find("[data-field-alias]").Change("Saved alias");
            harness.Page.Find("[data-field-save]").Click();
        }

        harness.AssertDraft(operation == SaveOperation.Domain ? "Original alias" : "Saved alias", FieldVisibility.Visible);
        harness.AssertOtherFieldDraft("Other draft");
        Assert.Equal(enabled ? 2 : 0, ChangedFields(context));
    }

    [Theory]
    [InlineData(false, EditedProperty.Hidden)]
    [InlineData(false, EditedProperty.Alias)]
    [InlineData(true, EditedProperty.Hidden)]
    [InlineData(true, EditedProperty.Alias)]
    public async Task UnchangedInputsAcceptServerValuesIndependently(bool enabled, EditedProperty editedProperty)
    {
        var fields = new DraftFields { DelayWrite = true, Canonicalize = true };
        using var context = CreateContext(fields, enabled);
        var harness = DraftPageHarness.Render(context, new ConsoleV4Options { Enabled = enabled });
        harness.Page.Find("[data-field-alias]").Change("Submitted alias");
        if (editedProperty == EditedProperty.Hidden) harness.MarkHidden();
        var save = harness.StartSave(SaveOperation.Field);
        harness.Page.WaitForAssertion(() => Assert.Equal(1, fields.Writes));
        if (editedProperty == EditedProperty.Alias) harness.Page.Find("[data-field-alias]").Change("Newer alias");
        else harness.MarkVisible();

        await harness.Page.InvokeAsync(() => fields.WriteGate.SetResult(Success()));
        await save;

        var expectedVisibility = editedProperty == EditedProperty.Alias ? FieldVisibility.Hidden : FieldVisibility.Visible;
        harness.AssertDraft(editedProperty == EditedProperty.Alias ? "Newer alias" : "Canonical alias", expectedVisibility);
        Assert.Equal(enabled ? 1 : 0, ChangedFields(context));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SavedInputsAdoptCanonicalServerValuesAndClearDirtyState(bool enabled)
    {
        var fields = new DraftFields { Canonicalize = true };
        using var context = CreateContext(fields, enabled);
        var harness = DraftPageHarness.Render(context, new ConsoleV4Options { Enabled = enabled });
        harness.Page.Find("[data-field-alias]").Change("Submitted alias");

        harness.ClickFieldSave();

        harness.AssertDraft("Canonical alias", FieldVisibility.Hidden);
        Assert.Equal(0, ChangedFields(context));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedSaveKeepsTheLatestDraftWithoutReloading(bool enabled)
    {
        var fields = new DraftFields { DelayWrite = true };
        using var context = CreateContext(fields, enabled);
        var harness = DraftPageHarness.Render(context, new ConsoleV4Options { Enabled = enabled });
        harness.Page.Find("[data-field-alias]").Change("Submitted alias");
        var save = harness.StartSave(SaveOperation.Field);
        harness.Page.WaitForAssertion(() => Assert.Equal(1, fields.Writes));
        harness.Page.Find("[data-field-alias]").Change("Retry alias");

        await harness.Page.InvokeAsync(() => fields.WriteGate.SetResult(new() { Succeeded = false, State = "Failed" }));
        await save;

        harness.AssertDraft("Retry alias", FieldVisibility.Visible);
        Assert.Equal(1, fields.Reads);
        Assert.Equal(enabled ? 1 : 0, ChangedFields(context));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RevertingDuringWriteRemainsDirtyUntilTheNextSave(bool enabled)
    {
        var fields = new DraftFields { DelayWrite = true };
        using var context = CreateContext(fields, enabled);
        var harness = DraftPageHarness.Render(context, new ConsoleV4Options { Enabled = enabled });
        harness.Page.Find("[data-field-alias]").Change("Submitted alias");
        var save = harness.StartSave(SaveOperation.Field);
        harness.Page.WaitForAssertion(() => Assert.Equal(1, fields.Writes));
        harness.Page.Find("[data-field-alias]").Change("Original alias");

        await harness.Page.InvokeAsync(() => fields.WriteGate.SetResult(Success()));
        await save;

        harness.AssertDraft("Original alias", FieldVisibility.Visible);
        Assert.Equal(enabled ? 1 : 0, ChangedFields(context));
        await harness.StartSave(SaveOperation.Field);
        Assert.Equal(("first_field", "Original alias", false), fields.Submitted);
        Assert.Equal(2, fields.Writes);
        Assert.Equal(0, ChangedFields(context));
    }

    public enum SaveOperation
    {
        Field,
        Domain
    }

    public enum EditedProperty
    {
        Alias,
        Hidden
    }

    private enum FieldVisibility
    {
        Visible,
        Hidden
    }

    private static ConsoleSetDomainResult Success() => new() { Succeeded = true, State = "Updated" };

    private static int ChangedFields(BunitContext context) =>
        context.Services.GetRequiredService<ConsoleAgentContextRegistry>().Current.Unsaved.ChangedFieldCount;

    private sealed class DraftPageHarness(IRenderedComponent<OperateLayerDetailPage> page, ConsoleV4Options options)
    {
        public IRenderedComponent<OperateLayerDetailPage> Page => page;

        public static DraftPageHarness Render(BunitContext context, ConsoleV4Options options)
        {
            var rendered = context.Render<OperateLayerDetailPage>(p => p.Add(c => c.ResourceId, "first"));
            if (options.Enabled)
            {
                rendered.WaitForAssertion(() => Assert.NotNull(rendered.Find("#layer-fields-tab")));
                rendered.Find("#layer-fields-tab").Click();
                rendered.WaitForAssertion(() => Assert.NotEmpty(rendered.FindAll("[data-field-row]")));
            }
            else
            {
                rendered.WaitForAssertion(() => Assert.NotEmpty(rendered.FindAll("[data-domain-save]")));
            }
            return new DraftPageHarness(rendered, options);
        }

        public void MarkHidden()
        {
            if (options.Enabled) page.Find("[data-field-visible]").Change(false);
            else page.Find("[data-field-hidden]").Change(true);
        }

        public void MarkVisible()
        {
            if (options.Enabled) page.Find("[data-field-visible]").Change(true);
            else page.Find("[data-field-hidden]").Change(false);
        }

        public void ClickFieldSave() =>
            page.Find(options.Enabled ? "[data-fields-save-all]" : "[data-field-save]").Click();

        public void EditOtherField(string alias)
        {
            var other = page.Find("[data-field-name='other_field']");
            other.QuerySelector("[data-field-alias]")!.Change(alias);
            if (options.Enabled) other.QuerySelector("[data-field-visible]")!.Change(false);
            else other.QuerySelector("[data-field-hidden]")!.Change(true);
        }

        public void AssertOtherFieldDraft(string expectedAlias)
        {
            Assert.Equal(expectedAlias, page.Find("[data-field-name='other_field'] [data-field-alias]").GetAttribute("value"));
            if (options.Enabled)
                Assert.False(page.Find("[data-field-name='other_field'] [data-field-visible]").HasAttribute("checked"));
            else
                Assert.True(page.Find("[data-field-name='other_field'] [data-field-hidden]").HasAttribute("checked"));
        }

        public void SaveFirstFieldDomain()
        {
            PrepareFirstFieldDomain();
            page.Find("[data-domain-save]").Click();
        }

        public Task StartSave(SaveOperation operation)
        {
            if (operation == SaveOperation.Domain)
            {
                PrepareFirstFieldDomain();
                return page.Find("[data-domain-save]").ClickAsync(new());
            }

            return page.Find(options.Enabled ? "[data-fields-save-all]" : "[data-field-save]").ClickAsync(new());
        }

        public void AssertDraft(string alias, FieldVisibility visibility)
        {
            var hidden = visibility == FieldVisibility.Hidden;
            Assert.Equal(alias, page.Find("[data-field-alias]").GetAttribute("value"));
            if (options.Enabled)
            {
                Assert.Equal(!hidden, page.Find("[data-field-visible]").HasAttribute("checked"));
                Assert.Equal(hidden ? "true" : "false", page.Find("[data-field-visible]").GetAttribute("data-field-hidden"));
            }
            else
            {
                Assert.Equal(hidden, page.Find("[data-field-hidden]").HasAttribute("checked"));
            }
        }

        private void PrepareFirstFieldDomain()
        {
            if (options.Enabled)
            {
                page.Find("[data-field-domain-edit='first_field']").Click();
                page.Find("[data-domain-type]").Change(ConsoleDomainKind.CodedValue.ToString());
                page.Find("[data-domain-name]").Change("codes");
                page.Find("[data-coded-code]").Change("1");
                page.Find("[data-coded-label]").Change("One");
            }
            else
            {
                page.Find("[data-domain-name]").Change("codes");
            }
        }
    }

    private static BunitContext CreateContext(DraftFields fields, bool enabled)
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddSingleton<NavigationManager>(new MountedNavigationManager("/console/"));
        context.AddConsoleNotifications();
        context.Services.AddSingleton(new ConsoleV4Options { Enabled = enabled });
        context.Services.AddSingleton<ConsoleAgentContextRegistry>();
        context.Services.AddSingleton<IConsoleLayerFieldsOperation>(fields);
        context.Services.AddSingleton<IOperateTransitionDataSource>(new FixedServicesDataSource(
            new OperateServiceDetail("terrain", "Terrain", "FeatureServer", "Running", "server",
                [new(7, "First", "Polygon", "first", "first")], [], [])));
        return context;
    }

    private sealed class DraftFields : IConsoleLayerFieldsOperation
    {
        public bool DelayWrite { get; init; }
        public bool DelayReadBack { get; init; }
        public bool Canonicalize { get; init; }
        public int Writes { get; private set; }
        public int Reads { get; private set; }
        public (string Name, string? Alias, bool Hidden)? Submitted { get; private set; }
        public TaskCompletionSource<ConsoleSetDomainResult> WriteGate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<ConsoleLayerFields> ReadGate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ConsoleLayerFields Current { get; private set; } = new()
        {
            Bound = true,
            LayerId = 7,
            Fields =
            [
                new() { Name = "first_field", Alias = "Original alias", Type = "esriFieldTypeString" },
                new() { Name = "other_field", Type = "esriFieldTypeString" }
            ]
        };

        public Task<ConsoleLayerFields> GetFieldsAsync(int layerId, CancellationToken cancellationToken = default)
        {
            Reads++;
            return DelayReadBack && Reads > 1 ? ReadGate.Task : Task.FromResult(Current);
        }

        public async Task<ConsoleSetDomainResult> SetFieldConfigurationAsync(int layerId, ConsoleFieldConfigurationChange change,
            CancellationToken cancellationToken = default)
        {
            var (fieldName, alias, hidden) = (change.FieldName, change.Alias, change.Hidden);
            Submitted = (fieldName, alias, hidden);
            var result = await Save();
            if (result.Succeeded)
            {
                Current = Current with
                {
                    Fields = Current.Fields.Select(field => field.Name == fieldName
                        ? field with { Alias = Canonicalize ? "Canonical alias" : alias, Hidden = Canonicalize || hidden }
                        : field).ToArray()
                };
            }
            return result;
        }

        public Task<ConsoleSetDomainResult> SetDomainAsync(int layerId, ConsoleDomainAuthoring authoring,
            CancellationToken cancellationToken = default) => Save();

        public Task<ConsoleSetDomainResult> SetCodedValueDomainAsync(int layerId, ConsoleCodedValueDomainChange change,
            CancellationToken cancellationToken = default) => Save();

        private Task<ConsoleSetDomainResult> Save()
        {
            Writes++;
            return DelayWrite ? WriteGate.Task : Task.FromResult(Success());
        }
    }
}
