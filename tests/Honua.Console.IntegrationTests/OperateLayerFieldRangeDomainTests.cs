using System.Text.Json;
using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed class OperateLayerFieldRangeDomainTests
{
    private const string ResourceId = "conn-1-layer-7";
    private const int LayerId = 7;

    private static readonly ConsoleCodedValueDomainChange ElevationHighCode = new()
    {
        FieldName = "elevation",
        DomainName = "elevation_codes",
        CodedValues = [new ConsoleCodedValue("2", "High")],
    };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Save_AuthorsRangeDomainWithDefaultAndPolicies_IssuesUpdateAndReReadsFields(bool enabled)
    {
        var fields = new RecordingLayerFieldsOperation(new ConsoleLayerFields
        {
            Bound = true,
            LayerId = LayerId,
            Fields =
            [
                new ConsoleLayerField { Name = "elevation", Type = "esriFieldTypeDouble", Hidden = false },
            ],
        });

        var options = new ConsoleV4Options { Enabled = enabled };
        using var ctx = new Bunit.BunitContext();
        ctx.Services.AddSingleton<Microsoft.AspNetCore.Components.NavigationManager>(new MountedNavigationManager("/console/"));
        ctx.AddConsoleNotifications();
        ctx.Services.AddSingleton(options);
        ctx.Services.AddSingleton<ConsoleAgentContextRegistry>();
        ctx.JSInterop.Mode = Bunit.JSRuntimeMode.Loose;
        ctx.Services.AddSingleton<IOperateTransitionDataSource>(LayerData(ResourceId, LayerId));
        ctx.Services.AddSingleton<IConsoleLayerFieldsOperation>(fields);

        var page = ctx.Render<OperateLayerDetailPage>(p => p.Add(c => c.ResourceId, ResourceId));
        OpenElevationDomainEditor(page, options);

        var registry = ctx.Services.GetRequiredService<ConsoleAgentContextRegistry>();
        Assert.Equal(enabled ? 1 : 0, page.FindAll(".console-page-heading-v4").Count);
        AssertRangeSelection(registry, options);

        FillElevationRangeDomain(page, options);
        if (enabled)
        {
            Assert.True(registry.Current.Unsaved.ChangedFieldCount >= 2);
            Assert.DoesNotContain("elevation_range", System.Text.Json.JsonSerializer.Serialize(registry.Current.Unsaved), StringComparison.Ordinal);
        }
        page.Find("[data-domain-save]").Click();

        page.WaitForAssertion(() => Assert.Single(fields.DomainUpdates), TimeSpan.FromSeconds(5));
        AssertRangeDomainRequest(fields.DomainUpdates[0]);
        Assert.Equal(2, fields.GetCount);

        page.WaitForAssertion(
            () => Assert.Contains("range", page.Find("[data-field-domain]").TextContent, StringComparison.OrdinalIgnoreCase),
            TimeSpan.FromSeconds(5));
        Assert.Contains("default", page.Find("[data-field-default]").TextContent, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Updated", page.Find("[data-domain-result]").TextContent, StringComparison.Ordinal);
        if (enabled)
        {
            page.WaitForAssertion(() => Assert.Equal(0, registry.Current.Unsaved.ChangedFieldCount));
            Assert.Equal(0, registry.Current.Unsaved.PendingOperationCount);
            CatalogAdminPreview.Capture("data-layer-detail-domain-saved", page.Markup);
        }
    }

    private static void OpenElevationDomainEditor(
        IRenderedComponent<OperateLayerDetailPage> page,
        ConsoleV4Options options)
    {
        if (options.Enabled)
        {
            page.WaitForAssertion(() => Assert.NotNull(page.Find("#layer-fields-tab")), TimeSpan.FromSeconds(5));
            page.Find("#layer-fields-tab").Click();
            page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("[data-field-domain-edit='elevation']")), TimeSpan.FromSeconds(5));
            page.Find("[data-field-domain-edit='elevation']").Click();
        }

        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("[data-domain-save]")), TimeSpan.FromSeconds(5));
    }

    private static void AssertRangeSelection(ConsoleAgentContextRegistry registry, ConsoleV4Options options)
    {
        if (!options.Enabled)
        {
            Assert.Empty(registry.Current.Selection);
            return;
        }

        var entity = Assert.Single(registry.Current.Selection);
        Assert.Equal(ConsoleAgentEntityKind.Layer, entity.Kind);
        Assert.Equal(LayerId.ToString(), entity.Id);
        Assert.Equal(ResourceId, entity.ResourceId);
        Assert.Equal($"/operate/layers/{ResourceId}", ConsoleAgentRoutes.ForEntity(entity));
        Assert.Equal(ConsoleAgentRoutes.ForEntity(entity), registry.Current.Route);
        Assert.Equal(0, registry.Current.Unsaved.ChangedFieldCount);
    }

    private static void FillElevationRangeDomain(
        IRenderedComponent<OperateLayerDetailPage> page,
        ConsoleV4Options options)
    {
        if (!options.Enabled) page.Find("[data-domain-field]").Change("elevation");
        page.Find("[data-domain-type]").Change(ConsoleDomainKind.Range.ToString());
        page.Find("[data-domain-name]").Change("elevation_range");
        page.Find("[data-domain-range-min]").Change("0");
        page.Find("[data-domain-range-max]").Change("8848");
        page.Find("[data-domain-merge-policy]").Change("esriMPTDefaultValue");
        page.Find("[data-domain-split-policy]").Change("esriSPTDuplicate");
        page.Find("[data-domain-default-value]").Change("0");
    }

    private static void AssertRangeDomainRequest((int LayerId, ConsoleDomainAuthoring Authoring) update)
    {
        var authoring = update.Authoring;
        Assert.Equal(LayerId, update.LayerId);
        Assert.Equal("elevation", authoring.FieldName);
        Assert.Equal(ConsoleDomainKind.Range, authoring.Kind);
        Assert.Equal("elevation_range", authoring.DomainName);
        Assert.Equal(0, authoring.RangeMin);
        Assert.Equal(8848, authoring.RangeMax);
        Assert.Equal("esriMPTDefaultValue", authoring.MergePolicy);
        Assert.Equal("esriSPTDuplicate", authoring.SplitPolicy);
        Assert.Equal(ConsoleDefaultValueIntent.Set, authoring.DefaultValueIntent);
        Assert.Equal("0", authoring.DefaultValueText);
    }

    [Fact]
    public async Task CON_006_DefaultValueUpdate_FailsClosedWithoutPut()
    {
        var client = new RecordingAdminClient();
        var operation = new HonuaServerConsoleLayerFieldsOperation(client);

        var result = await operation.SetDomainAsync(LayerId, new ConsoleDomainAuthoring
        {
            FieldName = "elevation",
            DomainName = "elevation_range",
            Kind = ConsoleDomainKind.Range,
            RangeMin = 0,
            RangeMax = 8848,
            MergePolicy = "esriMPTDefaultValue",
            SplitPolicy = "esriSPTDuplicate",
            DefaultValueIntent = ConsoleDefaultValueIntent.Set,
            DefaultValueText = "0",
        });

        Assert.False(result.Succeeded);
        Assert.Equal("Unsupported", result.State);
        Assert.Null(client.LastUpdate);
    }

    [Fact]
    public async Task CON_006_ClearDefaultValue_FailsClosedWithoutPut()
    {
        var client = new RecordingAdminClient();
        var operation = new HonuaServerConsoleLayerFieldsOperation(client);

        var result = await operation.SetDomainAsync(LayerId, new ConsoleDomainAuthoring
        {
            FieldName = "elevation",
            Kind = ConsoleDomainKind.None,
            DefaultValueIntent = ConsoleDefaultValueIntent.Clear,
        });

        Assert.False(result.Succeeded);
        Assert.Equal("Unsupported", result.State);
        Assert.Null(client.LastUpdate);
    }

    [Fact]
    public async Task CON_007_NumericCodedValues_RoundTripAsNumbers()
    {
        var client = new RecordingAdminClient();
        var operation = new HonuaServerConsoleLayerFieldsOperation(client);

        var read = await operation.GetFieldsAsync(LayerId);
        Assert.Equal("1", Assert.Single(Assert.Single(read.Fields).CodedValues).Code);

        var result = await operation.SetCodedValueDomainAsync(LayerId, ElevationHighCode);

        Assert.True(result.Succeeded);
        var update = Assert.Single(client.LastUpdate!.Fields);
        Assert.Equal("Elevation", update.Alias);
        var code = Assert.Single(update.Domain!.CodedValues).Code;
        Assert.Equal(JsonValueKind.Number, code.ValueKind);
        Assert.Equal(2, code.GetInt32());
    }

    [Fact]
    public async Task RealOperation_NullFieldsOnPrerequisiteRead_ReportsMissingWithoutPut()
    {
        // System.Text.Json overwrites the DTO's empty initializer when the server sends an explicit null.
        var nullFields = JsonSerializer.Deserialize<HonuaAdminLayerFields>(
            "{\"layerId\":7,\"fields\":null}", new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Null(nullFields.Fields);
        var client = new RecordingAdminClient(nullFields);
        var operation = new HonuaServerConsoleLayerFieldsOperation(client);

        var result = await operation.SetCodedValueDomainAsync(LayerId, ElevationHighCode);

        Assert.False(result.Succeeded);
        Assert.Equal("Missing", result.State);
        Assert.Null(client.LastUpdate);
    }

    [Fact]
    public async Task RealOperation_InvalidRange_RejectsWithoutPut()
    {
        var client = new RecordingAdminClient();
        var operation = new HonuaServerConsoleLayerFieldsOperation(client);

        var result = await operation.SetDomainAsync(LayerId, new ConsoleDomainAuthoring
        {
            FieldName = "elevation",
            Kind = ConsoleDomainKind.Range,
            RangeMin = 100,
            RangeMax = 10,
        });

        Assert.False(result.Succeeded);
        Assert.Equal("Invalid", result.State);
        // The invalid range never reached the server.
        Assert.Null(client.LastUpdate);
    }

    [Fact]
    public async Task V4_DomainEditsMadeDuringSaveStayUnsaved()
    {
        var gate = new TaskCompletionSource();
        var fields = new RecordingLayerFieldsOperation(new ConsoleLayerFields
        {
            Bound = true,
            LayerId = LayerId,
            Fields = [new ConsoleLayerField { Name = "elevation", Type = "esriFieldTypeDouble", Hidden = false }],
        })
        { DomainSaveGate = gate };
        using var ctx = new Bunit.BunitContext();
        ctx.Services.AddSingleton<Microsoft.AspNetCore.Components.NavigationManager>(new MountedNavigationManager("/console/"));
        ctx.AddConsoleNotifications();
        ctx.Services.AddSingleton(new ConsoleV4Options { Enabled = true });
        ctx.Services.AddSingleton<ConsoleAgentContextRegistry>();
        ctx.JSInterop.Mode = Bunit.JSRuntimeMode.Loose;
        ctx.Services.AddSingleton<IOperateTransitionDataSource>(LayerData(ResourceId, LayerId));
        ctx.Services.AddSingleton<IConsoleLayerFieldsOperation>(fields);
        var page = ctx.Render<OperateLayerDetailPage>(p => p.Add(c => c.ResourceId, ResourceId));
        page.WaitForAssertion(() => Assert.NotNull(page.Find("#layer-fields-tab")), TimeSpan.FromSeconds(5));
        page.Find("#layer-fields-tab").Click();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("[data-field-domain-edit='elevation']")), TimeSpan.FromSeconds(5));
        page.Find("[data-field-domain-edit='elevation']").Click();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("[data-domain-save]")), TimeSpan.FromSeconds(5));
        var registry = ctx.Services.GetRequiredService<ConsoleAgentContextRegistry>();

        page.Find("[data-domain-type]").Change(ConsoleDomainKind.Range.ToString());
        page.Find("[data-domain-name]").Change("elevation_range");
        page.Find("[data-domain-range-min]").Change("0");
        page.Find("[data-domain-range-max]").Change("100");
        page.Find("[data-domain-save]").Click();
        page.Find("[data-field-alias]").Change("Elevation meters");
        await page.InvokeAsync(gate.SetResult);

        page.WaitForAssertion(() => Assert.Contains("Updated", page.Find("[data-domain-result]").TextContent, StringComparison.Ordinal), TimeSpan.FromSeconds(5));
        Assert.Equal("elevation_range", fields.DomainUpdates[0].Authoring.DomainName);
        Assert.Equal("Elevation meters", page.Find("[data-field-alias]").GetAttribute("value"));
        Assert.Equal(1, registry.Current.Unsaved.ChangedFieldCount);
    }

    private sealed class RecordingLayerFieldsOperation : IConsoleLayerFieldsOperation
    {
        private ConsoleLayerFields _state;

        public RecordingLayerFieldsOperation(ConsoleLayerFields initial) => _state = initial;

        public int GetCount { get; private set; }
        public TaskCompletionSource? DomainSaveGate { get; init; }

        public List<(int LayerId, ConsoleDomainAuthoring Authoring)> DomainUpdates { get; } = [];

        public Task<ConsoleLayerFields> GetFieldsAsync(int layerId, CancellationToken cancellationToken = default)
        {
            GetCount++;
            return Task.FromResult(_state);
        }

        public Task<ConsoleSetDomainResult> SetCodedValueDomainAsync(
            int layerId, ConsoleCodedValueDomainChange change, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ConsoleSetDomainResult { Succeeded = true, State = "Updated" });

        public Task<ConsoleSetDomainResult> SetDomainAsync(
            int layerId, ConsoleDomainAuthoring authoring, CancellationToken cancellationToken = default)
        {
            DomainUpdates.Add((layerId, authoring));
            // Persist the authored domain + default so the page's re-read reflects it (server round-trip).
            _state = _state with
            {
                Fields = _state.Fields
                    .Select(f => f.Name == authoring.FieldName
                        ? f with
                        {
                            DomainName = authoring.DomainName,
                            DomainKind = authoring.Kind,
                            RangeMin = authoring.RangeMin,
                            RangeMax = authoring.RangeMax,
                            MergePolicy = authoring.MergePolicy,
                            SplitPolicy = authoring.SplitPolicy,
                            DefaultValueText = authoring.DefaultValueIntent == ConsoleDefaultValueIntent.Set
                                ? authoring.DefaultValueText
                                : f.DefaultValueText,
                        }
                        : f)
                    .ToArray(),
            };
            var saved = new ConsoleSetDomainResult { Succeeded = true, State = "Updated", Detail = "Saved." };
            return DomainSaveGate is { } gate ? gate.Task.ContinueWith(_ => saved, TaskScheduler.Default) : Task.FromResult(saved);
        }

        public Task<ConsoleSetDomainResult> SetFieldConfigurationAsync(
            int layerId, ConsoleFieldConfigurationChange change, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ConsoleSetDomainResult { Succeeded = true, State = "Updated" });
    }

    private sealed class RecordingAdminClient(HonuaAdminLayerFields? fieldsOverride = null) : UnusedAdminOperateClient
    {
        public HonuaAdminLayerFieldsUpdate? LastUpdate { get; private set; }

        public override Task<HonuaAdminEndpointResult<HonuaAdminLayerFields>> GetLayerFieldsAsync(
            int layerId, CancellationToken cancellationToken = default) =>
            Task.FromResult(HonuaAdminEndpointResult<HonuaAdminLayerFields>.FromData(
                fieldsOverride ?? new HonuaAdminLayerFields
                {
                    LayerId = layerId,
                    Fields =
                    [
                        new HonuaAdminLayerField
                        {
                            Name = "elevation",
                            Type = "esriFieldTypeDouble",
                            Alias = "Elevation",
                            Domain = new HonuaAdminFieldDomain
                            {
                                Name = "existing",
                                Type = "codedValue",
                                CodedValues =
                                [
                                    new HonuaAdminCodedValue
                                    {
                                        Code = JsonSerializer.SerializeToElement(1),
                                        Name = "Low",
                                    },
                                ],
                            },
                        },
                    ],
                }));

        public override Task<HonuaAdminEndpointResult<HonuaAdminLayerFields>> UpdateLayerFieldsAsync(
            int layerId, HonuaAdminLayerFieldsUpdate request, CancellationToken cancellationToken = default)
        {
            LastUpdate = request;
            var echoed = new HonuaAdminLayerFields
            {
                LayerId = layerId,
                Fields = request.Fields
                    .Select(f => new HonuaAdminLayerField
                    {
                        Name = f.Name,
                        Alias = f.Alias,
                        Hidden = f.Hidden ?? false,
                        Domain = f.Domain,
                        DefaultValue = f.DefaultValue,
                    })
                    .ToArray(),
            };
            return Task.FromResult(HonuaAdminEndpointResult<HonuaAdminLayerFields>.FromData(echoed));
        }
    }

    private static FixedServicesDataSource LayerData(string resourceId, int layerId) =>
        new(new OperateServiceDetail(
            "terrain-fs", "Terrain FeatureServer", "FeatureServer", "Running", "honua-server",
            [new OperateServiceLayer(layerId, "terrain", "Polygon", resourceId, "conn-1.terrain")],
            [],
            []));
}
