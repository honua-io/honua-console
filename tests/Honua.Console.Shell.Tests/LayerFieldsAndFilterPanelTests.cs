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
    public void FieldsTable_BatchSaveInvertsVisibleToHiddenAndEliminatesPerRowSaveButtons()
    {
        var fieldsOp = new FakeFieldsOperation(SampleFields());
        var unsaved = 0;

        using var ctx = CreateContext(fieldsOp);
        var panel = ctx.Render<LayerFieldsAndFilterPanel>(p => p
            .Add(c => c.LayerId, LayerId)
            .Add(c => c.UnsavedCountChanged, count => unsaved = count));

        panel.WaitForAssertion(() => Assert.Equal(3, panel.FindAll("[data-field-row]").Count));

        // No per-row Save button — only the unified toolbar batch Save button.
        Assert.Empty(panel.FindAll("[data-field-save]"));
        Assert.True(panel.Find("[data-fields-save-all]").HasAttribute("disabled"));

        // Visible checkbox inverts Hidden: status (Hidden=false) is checked; internal_id (Hidden=true) is unchecked.
        var statusVisible = panel.Find("[data-field-name='status'] [data-field-visible]");
        var internalVisible = panel.Find("[data-field-name='internal_id'] [data-field-visible]");
        Assert.True(statusVisible.HasAttribute("checked"));
        Assert.Equal("false", statusVisible.GetAttribute("data-field-hidden"));
        Assert.False(internalVisible.HasAttribute("checked"));
        Assert.Equal("true", internalVisible.GetAttribute("data-field-hidden"));

        // Edit two rows: change status alias + uncheck status Visible, and check internal_id Visible.
        panel.Find("[data-field-name='status'] [data-field-alias]").Input("Parcel Status");
        panel.Find("[data-field-name='status'] [data-field-visible]").Change(false);
        panel.Find("[data-field-name='internal_id'] [data-field-visible]").Change(true);

        Assert.Equal(3, unsaved);
        Assert.Equal(2, panel.FindAll("[data-field-dirty-indicator]").Count);
        Assert.Contains("(2)", panel.Find("[data-fields-save-all]").TextContent, StringComparison.Ordinal);

        // Batch save submits both dirty fields in one call and re-reads.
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
        var fieldsOp = new FakeFieldsOperation(SampleFields());
        var unsaved = 0;

        using var ctx = CreateContext(fieldsOp);
        var panel = ctx.Render<LayerFieldsAndFilterPanel>(p => p
            .Add(c => c.LayerId, LayerId)
            .Add(c => c.UnsavedCountChanged, count => unsaved = count));

        panel.WaitForAssertion(() => Assert.Equal(3, panel.FindAll("[data-field-row]").Count));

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

        // Open domain editor for 'status' — should pre-populate existing 2 coded rows and default value.
        panel.Find("[data-field-domain-edit='status']").Click();
        Assert.Single(panel.FindAll("[data-domain-modal]"));
        Assert.Equal(2, panel.FindAll("[data-coded-row]").Count);
        Assert.Equal("status_codes", panel.Find("[data-domain-name]").GetAttribute("value"));
        Assert.Equal("1", panel.Find("[data-domain-default-value]").GetAttribute("value"));

        // Add a 3rd coded value row, remove the 2nd row, and pick friendly Merge/Split policies.
        panel.Find("[data-coded-add]").Click();
        Assert.Equal(3, panel.FindAll("[data-coded-row]").Count);

        panel.FindAll("[data-coded-row]")[2].QuerySelector("[data-coded-code]")!.Input("3");
        panel.FindAll("[data-coded-row]")[2].QuerySelector("[data-coded-label]")!.Input("Archived");
        panel.FindAll("[data-coded-row]")[1].QuerySelector("[data-coded-remove]")!.Click();
        Assert.Equal(2, panel.FindAll("[data-coded-row]").Count);

        panel.Find("[data-domain-merge-policy]").Change("esriMPTDefaultValue");
        panel.Find("[data-domain-split-policy]").Change("esriSPTDuplicate");

        // Save without touching Default Value -> DefaultValueIntent must stay Unchanged!
        panel.Find("[data-domain-save]").Click();

        panel.WaitForAssertion(() => Assert.Single(fieldsOp.DomainUpdates));
        var authoring = fieldsOp.DomainUpdates[0];
        Assert.Equal("status", authoring.FieldName);
        Assert.Equal(ConsoleDomainKind.CodedValue, authoring.Kind);
        Assert.Equal("status_codes", authoring.DomainName);
        Assert.Equal("esriMPTDefaultValue", authoring.MergePolicy);
        Assert.Equal("esriSPTDuplicate", authoring.SplitPolicy);
        Assert.Equal(ConsoleDefaultValueIntent.Unchanged, authoring.DefaultValueIntent);
        Assert.Equal<ConsoleCodedValue>(
            [new ConsoleCodedValue("1", "Active"), new ConsoleCodedValue("3", "Archived")],
            authoring.CodedValues);

        // Modal closes on success and table shows updated pill.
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
        Assert.Equal(0, authoring.RangeMin);
        Assert.Equal(500, authoring.RangeMax);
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

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.MethodNotAllowed)]
    [InlineData(HttpStatusCode.NotImplemented)]
    public async Task ServerOperation_SyncSchema_GracefullyHandlesUnsupportedStatusCodes(HttpStatusCode status)
    {
        var handler = ScriptedHttpHandler.Returning(status);
        var baseUri = new Uri("https://honua.example/");
        using var adminHttp = new HttpClient(ScriptedHttpHandler.Returning(HttpStatusCode.OK, "{}")) { BaseAddress = baseUri };
        using var syncHttp = new HttpClient(handler) { BaseAddress = baseUri };
        using var adminClient = new HonuaAdminOperateHttpClient(adminHttp, new HonuaAdminOperateClientOptions(baseUri));
        using var operation = new HonuaServerConsoleLayerFieldsOperation(adminClient, syncHttp);

        var result = await operation.SyncSchemaAsync(LayerId);

        Assert.False(result.Succeeded);
        Assert.True(result.Unsupported);
        Assert.Equal("Unsupported", result.State);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("/api/v1/admin/metadata/layers/42/sync-schema", request.Uri!.AbsolutePath);
    }

    [Fact]
    public async Task ServerOperation_SyncSchema_ParsesApiResponseEnvelope()
    {
        const string payload = """
            {
              "success": true,
              "data": {
                "storageLayerId": 42,
                "layerId": 42,
                "addedFields": ["owner_name", "zoning_code"],
                "removedFields": ["legacy_col"],
                "updatedFields": [],
                "fields": [
                  { "name": "status", "type": "esriFieldTypeString", "alias": "Status", "hidden": false, "removed": false },
                  { "name": "owner_name", "type": "esriFieldTypeString", "alias": null, "hidden": false, "removed": false },
                  { "name": "zoning_code", "type": "esriFieldTypeString", "alias": null, "hidden": false, "removed": false },
                  { "name": "legacy_col", "type": "esriFieldTypeString", "alias": null, "hidden": true, "removed": true }
                ]
              }
            }
            """;
        var handler = ScriptedHttpHandler.Returning(HttpStatusCode.OK, payload);
        var baseUri = new Uri("https://honua.example/");
        using var adminHttp = new HttpClient(ScriptedHttpHandler.Returning(HttpStatusCode.OK, "{}")) { BaseAddress = baseUri };
        using var syncHttp = new HttpClient(handler) { BaseAddress = baseUri };
        using var adminClient = new HonuaAdminOperateHttpClient(adminHttp, new HonuaAdminOperateClientOptions(baseUri));
        using var operation = new HonuaServerConsoleLayerFieldsOperation(adminClient, syncHttp, adminApiKey: "test-key");

        var result = await operation.SyncSchemaAsync(LayerId);

        Assert.True(result.Succeeded);
        Assert.False(result.Unsupported);
        Assert.Equal("Synced", result.State);
        Assert.Equal<string>(["owner_name", "zoning_code"], result.AddedFields);
        Assert.Equal<string>(["legacy_col"], result.RemovedFields);
        Assert.Equal(4, result.TotalFieldCount);
        Assert.Contains("2 added", result.Detail, StringComparison.Ordinal);
        Assert.Contains("1 removed", result.Detail, StringComparison.Ordinal);
        Assert.Equal("test-key", Assert.Single(handler.Requests).ApiKey);
    }

    [Fact]
    public async Task ServerOperation_SyncSchema_SurfacesConflictProblemDetails()
    {
        const string problem = """{"title":"Not a PostGIS table","detail":"Layer 42 is not backed by an introspectable PostGIS table."}""";
        var handler = ScriptedHttpHandler.Returning(HttpStatusCode.Conflict, problem);
        var baseUri = new Uri("https://honua.example/");
        using var adminHttp = new HttpClient(ScriptedHttpHandler.Returning(HttpStatusCode.OK, "{}")) { BaseAddress = baseUri };
        using var syncHttp = new HttpClient(handler) { BaseAddress = baseUri };
        using var adminClient = new HonuaAdminOperateHttpClient(adminHttp, new HonuaAdminOperateClientOptions(baseUri));
        using var operation = new HonuaServerConsoleLayerFieldsOperation(adminClient, syncHttp);

        var result = await operation.SyncSchemaAsync(LayerId);

        Assert.False(result.Succeeded);
        Assert.False(result.Unsupported);
        Assert.Equal("Conflict", result.State);
        Assert.Contains("introspectable PostGIS table", result.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ServerOperation_BatchSetFieldsConfiguration_SendsSinglePutPreservingDomains()
    {
        string? capturedPutBody = null;
        var handler = new DelegateHttpHandler(async (req, _) =>
        {
            if (req.Method == HttpMethod.Get)
            {
                const string getJson = """
                    {
                      "success": true,
                      "data": {
                        "layerId": 42,
                        "fields": [
                          {
                            "name": "status",
                            "type": "esriFieldTypeString",
                            "alias": "Status",
                            "hidden": false,
                            "domain": { "name": "status_codes", "type": "codedValue", "codedValues": [{ "code": "A", "name": "Active" }] }
                          },
                          {
                            "name": "area_sqm",
                            "type": "esriFieldTypeDouble",
                            "alias": "Area",
                            "hidden": false
                          }
                        ]
                      }
                    }
                    """;
                return ScriptedHttpHandler.Response(HttpStatusCode.OK, getJson);
            }

            capturedPutBody = await req.Content!.ReadAsStringAsync();
            return ScriptedHttpHandler.Response(HttpStatusCode.OK, """{"success":true,"data":{"layerId":42,"fields":[]}}""");
        });

        var baseUri = new Uri("https://honua.example/");
        using var http = new HttpClient(handler) { BaseAddress = baseUri };
        using var adminClient = new HonuaAdminOperateHttpClient(http, new HonuaAdminOperateClientOptions(baseUri));
        using var operation = new HonuaServerConsoleLayerFieldsOperation(adminClient);

        var result = await operation.SetFieldsConfigurationAsync(
            LayerId,
            [
                new ConsoleFieldConfigurationChange("status", "Parcel Status", Hidden: true),
                new ConsoleFieldConfigurationChange("area_sqm", "Area (m²)", Hidden: false),
            ]);

        Assert.True(result.Succeeded);
        Assert.Equal(2, handler.CallCount); // 1 GET + 1 PUT
        Assert.NotNull(capturedPutBody);

        using var doc = JsonDocument.Parse(capturedPutBody!);
        var fields = doc.RootElement.GetProperty("fields");
        Assert.Equal(2, fields.GetArrayLength());
        Assert.Equal("status", fields[0].GetProperty("name").GetString());
        Assert.Equal("Parcel Status", fields[0].GetProperty("alias").GetString());
        Assert.True(fields[0].GetProperty("hidden").GetBoolean());
        Assert.Equal("status_codes", fields[0].GetProperty("domain").GetProperty("name").GetString());
        Assert.Equal("area_sqm", fields[1].GetProperty("name").GetString());
        Assert.Equal("Area (m²)", fields[1].GetProperty("alias").GetString());
        Assert.False(fields[1].GetProperty("hidden").GetBoolean());
    }

    private static BunitContext CreateContext(
        IConsoleLayerFieldsOperation fieldsOp,
        IConsoleLayerFilterOperation? filterOp = null)
    {
        var ctx = new BunitContext();
        ctx.JSInterop.SetupModule("./_content/Honua.Console.Shell/console-confirm-dialog.js").Mode = JSRuntimeMode.Loose;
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

    private sealed class FakeFieldsOperation : IConsoleLayerFieldsOperation
    {
        private ConsoleLayerFields _state;

        public FakeFieldsOperation(ConsoleLayerFields initial) => _state = initial;

        public List<IReadOnlyList<ConsoleFieldConfigurationChange>> BatchUpdates { get; } = [];
        public List<ConsoleDomainAuthoring> DomainUpdates { get; } = [];
        public ConsoleSyncSchemaResult? SyncResult { get; init; }
        public ConsoleLayerField? AddFieldOnSync { get; init; }

        public Task<ConsoleLayerFields> GetFieldsAsync(int layerId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_state);

        public Task<ConsoleSetDomainResult> SetCodedValueDomainAsync(
            int layerId, string fieldName, string domainName,
            IReadOnlyList<ConsoleCodedValue> codedValues, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ConsoleSetDomainResult { Succeeded = true, State = "Updated" });

        public Task<ConsoleSetDomainResult> SetDomainAsync(
            int layerId, ConsoleDomainAuthoring authoring, CancellationToken cancellationToken = default)
        {
            DomainUpdates.Add(authoring);
            _state = _state with
            {
                Fields = _state.Fields.Select(f => f.Name == authoring.FieldName
                    ? f with
                    {
                        DomainKind = authoring.Kind,
                        DomainName = authoring.DomainName,
                        CodedValues = authoring.CodedValues,
                        RangeMin = authoring.RangeMin,
                        RangeMax = authoring.RangeMax,
                        MergePolicy = authoring.MergePolicy,
                        SplitPolicy = authoring.SplitPolicy,
                        DefaultValueText = authoring.DefaultValueIntent switch
                        {
                            ConsoleDefaultValueIntent.Set => authoring.DefaultValueText,
                            ConsoleDefaultValueIntent.Clear => null,
                            _ => f.DefaultValueText,
                        },
                    }
                    : f).ToArray(),
            };
            return Task.FromResult(new ConsoleSetDomainResult { Succeeded = true, State = "Updated", Detail = "Domain saved." });
        }

        public Task<ConsoleSetDomainResult> SetFieldConfigurationAsync(
            int layerId, string fieldName, string? alias, bool hidden, CancellationToken cancellationToken = default) =>
            SetFieldsConfigurationAsync(layerId, [new ConsoleFieldConfigurationChange(fieldName, alias, hidden)], cancellationToken);

        public Task<ConsoleSetDomainResult> SetFieldsConfigurationAsync(
            int layerId, IReadOnlyList<ConsoleFieldConfigurationChange> changes, CancellationToken cancellationToken = default)
        {
            BatchUpdates.Add(changes);
            var map = changes.ToDictionary(c => c.FieldName, StringComparer.Ordinal);
            _state = _state with
            {
                Fields = _state.Fields.Select(f => map.TryGetValue(f.Name, out var change)
                    ? f with { Alias = string.IsNullOrWhiteSpace(change.Alias) ? null : change.Alias.Trim(), Hidden = change.Hidden }
                    : f).ToArray(),
            };
            return Task.FromResult(new ConsoleSetDomainResult { Succeeded = true, State = "Updated", Detail = $"Saved {changes.Count} field(s)." });
        }

        public Task<ConsoleSyncSchemaResult> SyncSchemaAsync(int layerId, CancellationToken cancellationToken = default)
        {
            if (AddFieldOnSync is { } added)
            {
                _state = _state with { Fields = [.. _state.Fields, added] };
            }

            return Task.FromResult(SyncResult ?? new ConsoleSyncSchemaResult { Succeeded = true, State = "Synced", Detail = "Up to date." });
        }
    }

    private sealed class FakeFilterOperation : IConsoleLayerFilterOperation
    {
        public string? SavedExpression { get; set; }
        public string SavedLanguage { get; set; } = "arcgis-sql";
        public (string Expression, string Language)? LastSave { get; private set; }
        public int ClearCalls { get; private set; }

        public Task<ConsoleLayerFilter> GetFilterAsync(int layerId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ConsoleLayerFilter
            {
                Bound = true,
                LayerId = layerId,
                HasFilter = SavedExpression is not null,
                Expression = SavedExpression ?? string.Empty,
                Language = SavedLanguage,
            });

        public Task<ConsoleSetLayerFilterResult> SaveFilterAsync(
            int layerId, string expression, string language, CancellationToken cancellationToken = default)
        {
            SavedExpression = expression.Trim();
            SavedLanguage = language;
            LastSave = (SavedExpression, language);
            return Task.FromResult(new ConsoleSetLayerFilterResult { Succeeded = true, State = "Saved", Detail = "Filter saved." });
        }

        public Task<ConsoleSetLayerFilterResult> ClearFilterAsync(int layerId, CancellationToken cancellationToken = default)
        {
            ClearCalls++;
            SavedExpression = null;
            return Task.FromResult(new ConsoleSetLayerFilterResult { Succeeded = true, State = "Cleared", Detail = "Filter cleared." });
        }
    }

    private sealed class DelegateHttpHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        public int CallCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CallCount++;
            return respond(request, cancellationToken);
        }
    }
}
