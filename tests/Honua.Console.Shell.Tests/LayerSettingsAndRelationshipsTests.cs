using System.Net;
using System.Text;
using System.Text.Json;
using Bunit;
using Honua.Console.Contracts;
using Honua.Console.Shell.Components.Operate;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Services;
using Honua.Console.TestSupport;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.Shell.Tests;

public sealed class LayerSettingsAndRelationshipsTests
{
    private static readonly Uri BaseAddress = new("https://honua.test");
    private static readonly Uri PrefixedBaseAddress = new("https://honua.test/honua/");

    private static readonly OperateServiceLayer ParcelsLayer =
        new(41, "Maui Parcels", "Polygon", "conn-1-layer-5", "parcels") { ServiceLayerIndex = new ServiceLayerIndex(5) };

    private static readonly ConsoleLayerSettingsAddress MauiParcelsAddress = new(41, "maui_service", new ServiceLayerIndex(5));

    private static readonly ConsoleLayerField[] SampleFields =
    [
        new() { Name = "objectid", Type = "integer", Alias = "Object ID" },
        new() { Name = "parcel_name", Type = "string", Alias = "Parcel Name" },
        new() { Name = "globalid", Type = "uuid", Alias = "Global ID" },
        new() { Name = "updated_at", Type = "timestamp with time zone", Alias = "Updated At" },
    ];

    private const string FullMetadataJson = """
        {
          "success": true,
          "data": {
            "serviceLayerIndex": 5,
            "layerId": 5,
            "layerName": "Maui Parcels",
            "editingPolicy": {
              "allowCreate": true,
              "allowUpdate": true,
              "allowDelete": false,
              "supportsAttachments": true,
              "globalIdField": "globalid",
              "canModify": true
            },
            "display": { "minScale": 50000, "maxScale": 500, "defaultVisibility": true, "displayField": "parcel_name" },
            "timeInfo": { "startTimeField": "updated_at" }
          }
        }
        """;

    [Fact]
    public async Task GetSettingsAsync_HydratesEditingPolicyDisplayAndTimeInfo()
    {
        var paths = new List<string>();
        var httpClient = CreateHttpClient(PrefixedBaseAddress, request =>
        {
            paths.Add(request.RequestUri!.AbsolutePath);
            return JsonResponse(HttpStatusCode.OK, FullMetadataJson);
        });

        var operation = new HonuaServerConsoleLayerMetadataOperation(CreateOperateClient(), httpClient);
        var snapshot = await operation.GetSettingsAsync(MauiParcelsAddress);

        Assert.Equal(["/honua/api/v1/admin/services/maui_service/layers/5/metadata"], paths);
        Assert.True(snapshot.Hydrated && snapshot.EditingHydrated && snapshot.DisplayHydrated);
        Assert.Equal(50000d, snapshot.MinScale);
        Assert.Equal(500d, snapshot.MaxScale);
        Assert.Equal("parcel_name", snapshot.DisplayField);
        Assert.Equal("updated_at", snapshot.TimeField);
        Assert.Equal("globalid", snapshot.GlobalIdField);
        Assert.True(snapshot.AllowCreate);
        Assert.True(snapshot.AllowUpdate);
        Assert.False(snapshot.AllowDelete);
        Assert.True(snapshot.SupportsAttachments);
    }

    [Fact]
    public async Task GetSettingsAsync_FallsBackToStorageDisplayEndpointWhenMetadataIs404()
    {
        var paths = new List<string>();
        var httpClient = CreateHttpClient(BaseAddress, request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            paths.Add(path);
            return path.EndsWith("/metadata", StringComparison.Ordinal)
                ? JsonResponse(HttpStatusCode.NotFound, """{"title":"Not Found"}""")
                : JsonResponse(HttpStatusCode.OK, """{"success":true,"data":{"minScale":100000,"maxScale":0,"displayField":"parcel_name","timeInfo":{"startTimeField":"updated_at"}}}""");
        });

        var operation = new HonuaServerConsoleLayerMetadataOperation(CreateOperateClient(), httpClient);
        var snapshot = await operation.GetSettingsAsync(MauiParcelsAddress);

        Assert.Equal(2, paths.Count);
        Assert.Equal("/api/v1/admin/metadata/layers/41/display", paths[1]);
        Assert.True(snapshot.Hydrated && snapshot.DisplayHydrated);
        Assert.False(snapshot.EditingHydrated);
        Assert.Equal(100000d, snapshot.MinScale);
        Assert.Equal("parcel_name", snapshot.DisplayField);
        Assert.Equal("updated_at", snapshot.TimeField);
    }

    [Fact]
    public async Task GetSettingsAsync_OlderServer404OnBothRoutes_ReturnsUnavailableGracefully()
    {
        var httpClient = CreateHttpClient(BaseAddress, _ => JsonResponse(HttpStatusCode.NotFound, """{"title":"Not Found"}"""));
        var operation = new HonuaServerConsoleLayerMetadataOperation(CreateOperateClient(), httpClient);

        var snapshot = await operation.GetSettingsAsync(MauiParcelsAddress);

        Assert.False(snapshot.Hydrated);
        Assert.False(snapshot.EditingHydrated);
        Assert.False(snapshot.DisplayHydrated);
    }

    [Fact]
    public async Task SetEditingAsync_WithDisplayAndTimeSettings_SendsCombinedPutBody()
    {
        HttpRequestMessage? captured = null;
        string? body = null;
        var httpClient = CreateHttpClient(BaseAddress, request =>
        {
            captured = request;
            body = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            return JsonResponse(HttpStatusCode.OK, """{"success":true,"data":{"layerId":5,"display":{"minScale":25000,"maxScale":null,"displayField":"parcel_name"}}}""");
        });

        var operation = new HonuaServerConsoleLayerMetadataOperation(CreateOperateClient(), httpClient);
        var result = await operation.SetEditingAsync(CreateCombinedChange());

        Assert.True(result.Succeeded, result.Detail);
        Assert.Equal(HttpMethod.Put, captured!.Method);
        Assert.Equal("/api/v1/admin/services/maui_service/layers/5/metadata", captured.RequestUri!.AbsolutePath);
        AssertCombinedPutBody(body!);
    }

    [Theory]
    [InlineData("""{"success":true,"data":{"layerId":5}}""")]
    [InlineData("")]
    public async Task SetEditingAsync_WhenServerOmitsDisplayConfirmation_ReportsFailure(string responseBody)
    {
        var httpClient = CreateHttpClient(BaseAddress, _ => JsonResponse(HttpStatusCode.OK, responseBody));
        var operation = new HonuaServerConsoleLayerMetadataOperation(CreateOperateClient(), httpClient);

        var result = await operation.SetEditingAsync(CreateCombinedChange());

        Assert.False(result.Succeeded);
        Assert.Equal("Unsupported", result.State);
        Assert.Contains("display settings", result.Detail, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SetEditingAsync_NonFeatureServerLayer_SendsPutToStorageDisplayRoute()
    {
        HttpRequestMessage? captured = null;
        string? body = null;
        var httpClient = CreateHttpClient(BaseAddress, request =>
        {
            captured = request;
            body = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            return JsonResponse(HttpStatusCode.OK, """{"success":true,"data":{"layerId":5,"display":{"minScale":25000,"maxScale":null,"displayField":"parcel_name"}}}""");
        });

        var operation = new HonuaServerConsoleLayerMetadataOperation(CreateOperateClient(), httpClient);
        var result = await operation.SetEditingAsync(new ConsoleLayerEditingChange
        {
            ServiceName = string.Empty,
            StorageLayerId = 41,
            MinScale = 12000,
            ClearTimeField = true,
        });

        Assert.True(result.Succeeded, result.Detail);
        Assert.Equal(HttpMethod.Put, captured!.Method);
        Assert.Equal("/api/v1/admin/metadata/layers/41/display", captured.RequestUri!.AbsolutePath);
        using var doc = JsonDocument.Parse(body!);
        Assert.Equal(12000d, doc.RootElement.GetProperty("minScale").GetDouble());
        Assert.Equal(string.Empty, doc.RootElement.GetProperty("timeInfo").GetProperty("startTimeField").GetString());
    }

    [Fact]
    public void LayerSettingsPanel_WhenHydrated_RendersCheckboxesAndDateFilteredTimeFields()
    {
        var (ctx, metadata) = CreatePanelContext(CreateHydratedSnapshot());
        using var _ = ctx;
        var unsavedCounts = new List<int>();
        var cut = RenderSettingsPanel(ctx, [Exposure("maui", "FeatureServer")], unsavedCounts);
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("[data-editing-hydrated]")));

        Assert.Empty(cut.FindAll("[data-editing-service]"));
        Assert.Contains("maui", cut.Find("[data-editing-service-readonly]").TextContent, StringComparison.Ordinal);
        Assert.Equal("checkbox", cut.Find("[data-editing-create]").GetAttribute("type"));
        Assert.True(cut.Find("[data-editing-create]").HasAttribute("checked"));
        Assert.False(cut.Find("[data-editing-delete]").HasAttribute("checked"));
        Assert.Equal(["", "updated_at"], cut.FindAll("[data-settings-time-field] option").Select(o => o.GetAttribute("value")).ToArray());

        VerifyResetAndSaveFlow(cut, metadata, unsavedCounts);
    }

    [Fact]
    public void LayerSettingsPanel_EditingNoticeFollowsTheSavedPolicy()
    {
        var (ctx, _) = CreatePanelContext(CreateHydratedSnapshot() with { AllowCreate = false, AllowUpdate = false });
        using var _ = ctx;
        var cut = RenderSettingsPanel(ctx, [Exposure("maui", "FeatureServer")], []);
        cut.WaitForAssertion(() => Assert.Equal("off", cut.Find("[data-feature-editing-state]").GetAttribute("data-feature-editing-state")));

        cut.Find("[data-editing-update]").Change(true);
        cut.Find("[data-editing-save]").Click();

        cut.WaitForAssertion(() => Assert.Equal("on", cut.Find("[data-feature-editing-state]").GetAttribute("data-feature-editing-state")));
    }

    [Fact]
    public void LayerSettingsPanel_WhenUnhydrated_FallsBackToTriStateSelect()
    {
        var (ctx, _) = CreatePanelContext(ConsoleLayerSettingsSnapshot.Unavailable());
        using var _ = ctx;
        var exposures = new[] { Exposure("maui-a", "FeatureServer"), Exposure("maui-b", "FeatureServer") };
        var cut = RenderSettingsPanel(ctx, exposures, []);

        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("[data-editing-fallback]")));
        Assert.Equal(["maui-a", "maui-b"], cut.FindAll("[data-editing-service] option").Select(o => o.GetAttribute("value")).ToArray());
        Assert.Equal("SELECT", cut.Find("[data-editing-delete]").TagName, ignoreCase: true);
    }

    private static ConsoleLayerEditingChange CreateCombinedChange() => new()
    {
        ServiceName = "maui_service",
        ServiceLayerIndex = new ServiceLayerIndex(5),
        GlobalIdField = "globalid",
        AllowCreate = true,
        AllowUpdate = true,
        AllowDelete = false,
        SupportsAttachments = true,
        MinScale = 25000,
        ClearMaxScale = true,
        DisplayField = "parcel_name",
        TimeField = "updated_at",
    };

    private static void AssertCombinedPutBody(string body)
    {
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        Assert.Equal("globalid", root.GetProperty("editing").GetProperty("globalIdField").GetString());
        Assert.True(root.GetProperty("editing").GetProperty("create").GetBoolean());
        Assert.False(root.GetProperty("editing").GetProperty("delete").GetBoolean());
        Assert.Equal(25000d, root.GetProperty("display").GetProperty("minScale").GetDouble());
        Assert.True(root.GetProperty("display").GetProperty("clearMaxScale").GetBoolean());
        Assert.Equal("parcel_name", root.GetProperty("display").GetProperty("displayField").GetString());
        Assert.Equal("updated_at", root.GetProperty("timeInfo").GetProperty("startTimeField").GetString());
    }

    private static void VerifyResetAndSaveFlow(
        IRenderedComponent<LayerSettingsPanel> cut,
        FakeMetadataOperation metadata,
        List<int> unsavedCounts)
    {
        cut.Find("[data-editing-delete]").Change(true);
        cut.Find("[data-settings-min-scale]").Change("75000");
        Assert.Equal(2, unsavedCounts.Last());

        cut.Find("[data-settings-reset]").Click();
        Assert.Equal(0, unsavedCounts.Last());
        Assert.False(cut.Find("[data-editing-delete]").HasAttribute("checked"));

        cut.Find("[data-editing-delete]").Change(true);
        cut.Find("[data-settings-min-scale]").Change("25000");
        cut.Find("[data-editing-save]").Click();

        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("[data-editing-result]")));
        var saved = Assert.Single(metadata.SavedChanges);
        Assert.Equal("maui", saved.ServiceName);
        Assert.Equal(new ServiceLayerIndex(5), saved.ServiceLayerIndex);
        Assert.Null(saved.StorageLayerId);
        Assert.True(saved.AllowDelete);
        Assert.Equal(25000d, saved.MinScale);
        Assert.Equal(0, unsavedCounts.Last());
    }

    private static ConsoleLayerSettingsSnapshot CreateHydratedSnapshot() => new()
    {
        Hydrated = true,
        EditingHydrated = true,
        DisplayHydrated = true,
        LayerId = 41,
        ServiceName = "maui",
        MinScale = 50000,
        MaxScale = 500,
        DisplayField = "parcel_name",
        TimeField = "updated_at",
        GlobalIdField = "globalid",
        AllowCreate = true,
        AllowUpdate = true,
        AllowDelete = false,
        SupportsAttachments = true,
    };

    private static (BunitContext Context, FakeMetadataOperation Metadata) CreatePanelContext(ConsoleLayerSettingsSnapshot snapshot)
    {
        var ctx = new BunitContext();
        _ = new NumberCheckInterop(ctx);
        ctx.Services.AddSingleton<IConsoleNotificationService, ConsoleNotificationService>();
        var metadata = new FakeMetadataOperation { Snapshot = snapshot };
        ctx.Services.AddSingleton<IConsoleLayerMetadataOperation>(metadata);
        return (ctx, metadata);
    }

    private static IRenderedComponent<LayerSettingsPanel> RenderSettingsPanel(
        BunitContext ctx,
        IReadOnlyList<OperateLayerExposure> exposures,
        List<int> unsavedCounts) =>
        ctx.Render<LayerSettingsPanel>(p => p
            .Add(x => x.Exposures, exposures)
            .Add(x => x.Fields, SampleFields)
            .Add(x => x.UnsavedCountChanged, count => unsavedCounts.Add(count)));

    private static OperateLayerExposure Exposure(string serviceName, string protocols) =>
        new(new OperateServiceDetail(serviceName, serviceName, protocols, "Running", "honua-server", [ParcelsLayer], [], []), ParcelsLayer);

    private static HttpResponseMessage JsonResponse(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static HttpClient CreateHttpClient(Uri baseAddress, Func<HttpRequestMessage, HttpResponseMessage> responder) =>
        new(new StubHandler(responder)) { BaseAddress = baseAddress };

    private static IHonuaAdminOperateClient CreateOperateClient() =>
        new HonuaAdminOperateHttpClient(
            CreateHttpClient(BaseAddress, _ => JsonResponse(HttpStatusCode.OK, "{}")),
            new HonuaAdminOperateClientOptions(BaseAddress, "test-key"));

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            _ = request.Content?.ReadAsStringAsync(cancellationToken).GetAwaiter().GetResult();
            return Task.FromResult(responder(request));
        }
    }

    private sealed class FakeMetadataOperation : IConsoleLayerMetadataOperation
    {
        public ConsoleLayerSettingsSnapshot Snapshot { get; init; } = ConsoleLayerSettingsSnapshot.Unavailable();
        public List<ConsoleLayerEditingChange> SavedChanges { get; } = [];

        public Task<ConsoleLayerSettingsSnapshot> GetSettingsAsync(ConsoleLayerSettingsAddress address, CancellationToken cancellationToken = default) =>
            Task.FromResult(Snapshot);

        public Task<ConsoleSetLayerMetadataResult> SetEditingAsync(ConsoleLayerEditingChange change, CancellationToken cancellationToken = default)
        {
            SavedChanges.Add(change);
            return Task.FromResult(new ConsoleSetLayerMetadataResult { Succeeded = true, State = "Updated", Detail = "Saved." });
        }
    }
}
