using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed class OperateLayerFieldAliasHiddenTests
{
    private const string ResourceId = "conn-1-layer-7";
    private const int LayerId = 7;

    [Theory]
    [InlineData(false, ResourceId, "/")]
    [InlineData(false, ResourceId, "/console/")]
    [InlineData(true, ResourceId, "/")]
    [InlineData(true, ResourceId, "/console/")]
    [InlineData(true, "7", "/console/")]
    [InlineData(true, "CONN-1-LAYER-7", "/console/")]
    public void Save_SetsAliasAndHidden_IssuesUpdateAndReReadsFields(bool enabled, string layerReference, string mount)
    {
        var fields = new RecordingLayerFieldsOperation(new ConsoleLayerFields
        {
            Bound = true,
            LayerId = LayerId,
            Fields =
            [
                new ConsoleLayerField { Name = "status", Type = "esriFieldTypeString", Alias = null, Hidden = false },
            ],
        });

        var options = new ConsoleV4Options { Enabled = enabled };
        using var ctx = new Bunit.BunitContext();
        ctx.Services.AddSingleton<Microsoft.AspNetCore.Components.NavigationManager>(new MountedNavigationManager(mount));
        ctx.AddConsoleNotifications();
        ctx.Services.AddSingleton(options);
        ctx.Services.AddSingleton<ConsoleAgentContextRegistry>();
        ctx.JSInterop.Mode = Bunit.JSRuntimeMode.Loose;
        ctx.Services.AddSingleton<IOperateTransitionDataSource>(LayerData(ResourceId, LayerId));
        ctx.Services.AddSingleton<IConsoleLayerFieldsOperation>(fields);

        var page = ctx.Render<OperateLayerDetailPage>(p => p.Add(c => c.ResourceId, layerReference));
        var run = new AliasRun { Page = page, Registry = ctx.Services.GetRequiredService<ConsoleAgentContextRegistry>(), Options = options, Mount = mount };
        OpenFieldsSection(run);

        Assert.Equal(enabled ? 1 : 0, page.FindAll(".console-page-heading-v4").Count);
        AssertInitialSelection(run);
        AuthorAliasAndHideField(run);

        page.WaitForAssertion(() => Assert.Single(fields.ConfigurationUpdates), TimeSpan.FromSeconds(5));
        var update = fields.ConfigurationUpdates[0];
        Assert.Equal(LayerId, update.LayerId);
        Assert.Equal("status", update.FieldName);
        Assert.Equal("Status code", update.Alias);
        Assert.True(update.Hidden);
        Assert.Equal(2, fields.GetCount);

        AssertSavedFieldState(run);
    }

    private sealed class AliasRun
    {
        public required IRenderedComponent<OperateLayerDetailPage> Page { get; init; }
        public required ConsoleAgentContextRegistry Registry { get; init; }
        public required ConsoleV4Options Options { get; init; }
        public required string Mount { get; init; }
    }

    private static void OpenFieldsSection(AliasRun run)
    {
        if (run.Options.Enabled)
        {
            run.Page.WaitForAssertion(() => Assert.NotNull(run.Page.Find("#layer-fields-tab")), TimeSpan.FromSeconds(5));
            Assert.NotNull(run.Page.Find("#layer-style-tab"));
            run.Page.Find("#layer-fields-tab").Click();
        }
        else
        {
            run.Page.WaitForAssertion(() => Assert.NotNull(run.Page.Find("[data-layer-style-link]")), TimeSpan.FromSeconds(5));
            Assert.Equal($"{run.Mount}operate/layers/{ResourceId}/style", run.Page.Find("[data-layer-style-link]").GetAttribute("href"));
        }

        run.Page.WaitForAssertion(() => Assert.NotEmpty(run.Page.FindAll("[data-field-row]")), TimeSpan.FromSeconds(5));
    }

    private static void AssertInitialSelection(AliasRun run)
    {
        if (!run.Options.Enabled)
        {
            Assert.Empty(run.Registry.Current.Selection);
            return;
        }

        var entity = Assert.Single(run.Registry.Current.Selection);
        Assert.Equal(ConsoleAgentEntityKind.Layer, entity.Kind);
        Assert.Equal(LayerId.ToString(), entity.Id);
        Assert.Equal(ResourceId, entity.ResourceId);
        Assert.Equal($"/operate/layers/{ResourceId}", ConsoleAgentRoutes.ForEntity(entity));
        Assert.Equal(ConsoleAgentRoutes.ForEntity(entity), run.Registry.Current.Route);
        Assert.Equal(0, run.Registry.Current.Unsaved.ChangedFieldCount);
        if (run.Mount == "/console/") CatalogAdminPreview.Capture("data-layer-detail", run.Page.Markup);
    }

    private static void AuthorAliasAndHideField(AliasRun run)
    {
        run.Page.Find("[data-field-alias]").Change("Status code");
        if (run.Options.Enabled)
        {
            run.Page.Find("[data-field-visible]").Change(false);
            Assert.Equal(2, run.Registry.Current.Unsaved.ChangedFieldCount);
            Assert.DoesNotContain("Status code", System.Text.Json.JsonSerializer.Serialize(run.Registry.Current.Unsaved), StringComparison.Ordinal);
            run.Page.Find("[data-fields-save-all]").Click();
        }
        else
        {
            run.Page.Find("[data-field-hidden]").Change(true);
            run.Page.Find("[data-field-save]").Click();
        }
    }

    private static void AssertSavedFieldState(AliasRun run)
    {
        run.Page.WaitForAssertion(
            () => Assert.Contains("Status code", run.Page.Find("[data-field-alias]").GetAttribute("value")!, StringComparison.Ordinal),
            TimeSpan.FromSeconds(5));
        if (run.Options.Enabled)
        {
            Assert.False(run.Page.Find("[data-field-visible]").HasAttribute("checked"));
            Assert.Equal("true", run.Page.Find("[data-field-visible]").GetAttribute("data-field-hidden"));
            Assert.Contains("Updated", run.Page.Find("[data-field-result]").TextContent, StringComparison.Ordinal);
            run.Page.WaitForAssertion(() => Assert.Equal(0, run.Registry.Current.Unsaved.ChangedFieldCount));
            Assert.Equal(0, run.Registry.Current.Unsaved.PendingOperationCount);
            if (run.Mount == "/console/") CatalogAdminPreview.Capture("data-layer-detail-alias-saved", run.Page.Markup);
        }
        else
        {
            Assert.True(run.Page.Find("[data-field-hidden]").HasAttribute("checked"));
            Assert.Contains("Updated", run.Page.Find("[data-field-result]").TextContent, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task CON_001_AliasUpdate_PreservesExistingDomain()
    {
        var client = new RecordingAdminClient();
        var operation = new HonuaServerConsoleLayerFieldsOperation(client);

        var result = await operation.SetFieldConfigurationAsync(
            LayerId, new ConsoleFieldConfigurationChange { FieldName = "status", Alias = "Status code", Hidden = true });

        Assert.True(result.Succeeded);
        Assert.NotNull(client.LastUpdate);
        var field = Assert.Single(client.LastUpdate!.Fields);
        Assert.Equal("status", field.Name);
        Assert.Equal("Status code", field.Alias);
        Assert.Equal(true, field.Hidden);
        Assert.Same(client.CurrentDomain, field.Domain);
    }

    private sealed class RecordingLayerFieldsOperation : IConsoleLayerFieldsOperation
    {
        private ConsoleLayerFields _state;

        public RecordingLayerFieldsOperation(ConsoleLayerFields initial) => _state = initial;

        public int GetCount { get; private set; }

        public List<(int LayerId, string FieldName, string? Alias, bool Hidden)> ConfigurationUpdates { get; } = [];

        public Task<ConsoleLayerFields> GetFieldsAsync(int layerId, CancellationToken cancellationToken = default)
        {
            GetCount++;
            return Task.FromResult(_state);
        }

        public Task<ConsoleSetDomainResult> SetCodedValueDomainAsync(
            int layerId, ConsoleCodedValueDomainChange change, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ConsoleSetDomainResult { Succeeded = true, State = "Updated" });

        public Task<ConsoleSetDomainResult> SetFieldConfigurationAsync(
            int layerId, ConsoleFieldConfigurationChange change, CancellationToken cancellationToken = default)
        {
            var (fieldName, alias, hidden) = (change.FieldName, change.Alias, change.Hidden);
            ConfigurationUpdates.Add((layerId, fieldName, alias, hidden));
            // Persist the change so the page's re-read reflects it (server round-trip).
            _state = _state with
            {
                Fields = _state.Fields
                    .Select(f => f.Name == fieldName ? f with { Alias = alias, Hidden = hidden } : f)
                    .ToArray(),
            };
            return Task.FromResult(new ConsoleSetDomainResult { Succeeded = true, State = "Updated", Detail = "Saved." });
        }
    }

    private sealed class RecordingAdminClient : UnusedAdminOperateClient
    {
        public HonuaAdminFieldDomain CurrentDomain { get; } = new()
        {
            Name = "status_domain",
            Type = "codedValue",
            CodedValues =
            [
                new HonuaAdminCodedValue
                {
                    Code = System.Text.Json.JsonSerializer.SerializeToElement(1),
                    Name = "Open",
                },
            ],
        };

        public HonuaAdminLayerFieldsUpdate? LastUpdate { get; private set; }

        public override Task<HonuaAdminEndpointResult<HonuaAdminLayerFields>> GetLayerFieldsAsync(
            int layerId, CancellationToken cancellationToken = default) =>
            Task.FromResult(HonuaAdminEndpointResult<HonuaAdminLayerFields>.FromData(
                new HonuaAdminLayerFields
                {
                    LayerId = layerId,
                    Fields = [new HonuaAdminLayerField { Name = "status", Domain = CurrentDomain }],
                }));

        public override Task<HonuaAdminEndpointResult<HonuaAdminLayerFields>> UpdateLayerFieldsAsync(
            int layerId, HonuaAdminLayerFieldsUpdate request, CancellationToken cancellationToken = default)
        {
            LastUpdate = request;
            var echoed = new HonuaAdminLayerFields
            {
                LayerId = layerId,
                Fields = request.Fields
                    .Select(f => new HonuaAdminLayerField { Name = f.Name, Alias = f.Alias, Hidden = f.Hidden ?? false })
                    .ToArray(),
            };
            return Task.FromResult(HonuaAdminEndpointResult<HonuaAdminLayerFields>.FromData(echoed));
        }
    }

    private static FixedServicesDataSource LayerData(string resourceId, int layerId) =>
        new(new OperateServiceDetail(
            "parcels-fs", "Parcels FeatureServer", "FeatureServer", "Running", "honua-server",
            [new OperateServiceLayer(layerId, "parcels", "Polygon", resourceId, "conn-1.parcels")],
            [],
            []));
}
