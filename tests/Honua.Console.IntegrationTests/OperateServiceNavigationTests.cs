using Bunit;
using Honua.Console.Shell.Models;
using Honua.Console.Shell.Pages;
using Honua.Console.Shell.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Honua.Console.IntegrationTests;

public sealed class OperateServiceNavigationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DelayedSettingsFromPreviousServiceCannotReplaceCurrentSettings(bool enabled)
    {
        using var context = Context(enabled);
        var operation = new DelayedSettingsOperation();
        context.Services.AddSingleton<IServiceConfigurationOperation>(operation);
        var page = context.Render<OperateServiceDetailPage>(p => p.Add(c => c.ServiceName, "first"));

        page.Render(p => p.Add(c => c.ServiceName, "second"));
        page.WaitForAssertion(() => Assert.Equal(["second-role"], ReadRolePills(page)));
        var renders = page.RenderCount;
        await page.InvokeAsync(() => operation.First.SetResult(Settings("first")));

        page.WaitForState(() => page.RenderCount > renders);
        Assert.Equal("second", page.Find("[data-service-detail]").GetAttribute("data-service-detail"));
        Assert.Equal(["second-role"], ReadRolePills(page));
        var registry = context.Services.GetRequiredService<ConsoleAgentContextRegistry>();
        Assert.Equal(0, registry.Current.Unsaved.PendingOperationCount);
        Assert.Equal(0, registry.Current.Unsaved.ChangedFieldCount);
    }

    [Theory]
    [InlineData(true, "protocols")]
    [InlineData(true, "access")]
    public async Task PreviousServiceSaveCannotChangeCurrentResultOrBusyState(bool enabled, string editor)
    {
        using var context = Context(enabled);
        var operation = new DelayedSettingsOperation { DelayFirstSettings = false };
        context.Services.AddSingleton<IServiceConfigurationOperation>(operation);
        var registry = context.Services.GetRequiredService<ConsoleAgentContextRegistry>();
        var page = context.Render<OperateServiceDetailPage>(p => p.Add(c => c.ServiceName, "first"));
        if (enabled) page.Find($"#service-{editor}-tab").Click();
        var firstSave = SaveAsync(page, editor);
        Assert.True(page.Find($"[data-save-{editor}]").HasAttribute("disabled"));
        Assert.Equal(enabled ? 1 : 0, registry.Current.Unsaved.PendingOperationCount);

        page.Render(p => p.Add(c => c.ServiceName, "second"));
        Assert.Equal(0, registry.Current.Unsaved.PendingOperationCount);
        var secondSave = SaveAsync(page, editor);
        Assert.True(page.Find($"[data-save-{editor}]").HasAttribute("disabled"));
        Assert.Equal(enabled ? 1 : 0, registry.Current.Unsaved.PendingOperationCount);
        await page.InvokeAsync(() => operation.FirstSave.SetResult(new()
        {
            Succeeded = true,
            State = "Updated",
            Detail = "Previous service saved"
        }));
        await firstSave;

        Assert.Equal(enabled ? 1 : 0, registry.Current.Unsaved.PendingOperationCount);
        Assert.True(page.Find($"[data-save-{editor}]").HasAttribute("disabled"));
        Assert.DoesNotContain("Previous service saved", page.Markup);
        Assert.Equal(["second-role"], ReadRolePills(page));
        await page.InvokeAsync(() => operation.SecondSave.SetResult(new()
        {
            Succeeded = true,
            State = "Updated",
            Detail = "Current service saved"
        }));
        await secondSave;
        Assert.Equal(0, registry.Current.Unsaved.PendingOperationCount);
        Assert.Contains("Current service saved", page.Markup);
    }

    [Fact]
    public async Task AnOpenAccessConfirmationClosesWhenAnotherServiceIsShown()
    {
        using var context = Context(true);
        context.Services.AddSingleton<IServiceConfigurationOperation>(new DelayedSettingsOperation { DelayFirstSettings = false });
        var page = context.Render<OperateServiceDetailPage>(p => p.Add(c => c.ServiceName, "first"));
        page.Find("#service-access-tab").Click();
        await page.Find("[data-save-access]").ClickAsync(new());
        Assert.Contains("first", page.Find("[data-console-confirm]").TextContent, StringComparison.Ordinal);

        page.Render(p => p.Add(c => c.ServiceName, "second"));

        Assert.Empty(page.FindAll("[data-console-confirm]"));
    }

    private static async Task SaveAsync(IRenderedComponent<OperateServiceDetailPage> page, string editor)
    {
        var save = page.Find($"[data-save-{editor}]").ClickAsync(new());
        if (editor == "access")
        {
            await save;
            save = page.Find("[data-console-confirm-accept]").ClickAsync(new());
        }

        await save;
    }

    [Theory]
    [InlineData(false, "protocols")]
    [InlineData(true, "protocols")]
    [InlineData(false, "access")]
    [InlineData(true, "access")]
    public async Task SuccessfulSavePreservesEditsInBothPanels(bool enabled, string editor)
    {
        using var context = Context(enabled);
        var operation = new DelayedSettingsOperation { DelayFirstSettings = false };
        context.Services.AddSingleton<IServiceConfigurationOperation>(operation);
        var page = context.Render<OperateServiceDetailPage>(p => p.Add(c => c.ServiceName, "first"));
        ReplaceReadRoles(page, "unsaved-role");
        page.Find("[data-protocol='Wms']").Change(true);
        if (enabled) page.Find($"#service-{editor}-tab").Click();
        var save = SaveAsync(page, editor);

        ReplaceReadRoles(page, "newer-role");
        page.Find("[data-protocol='FeatureServer']").Change(false);
        await page.InvokeAsync(() => operation.FirstSave.SetResult(new()
        {
            Succeeded = true,
            State = "Updated"
        }));
        await save;

        Assert.Equal(["newer-role"], ReadRolePills(page));
        Assert.False(page.Find("[data-protocol='FeatureServer']").HasAttribute("checked"));
        Assert.True(page.Find("[data-protocol='Wms']").HasAttribute("checked"));
        Assert.Equal(enabled ? 2 : 0,
            context.Services.GetRequiredService<ConsoleAgentContextRegistry>().Current.Unsaved.ChangedFieldCount);
    }

    [Theory]
    [InlineData(false, "protocols")]
    [InlineData(true, "protocols")]
    [InlineData(false, "access")]
    [InlineData(true, "access")]
    public async Task SettingsReadBackPreservesEditsMadeWhileReading(bool enabled, string editor)
    {
        using var context = Context(enabled);
        var operation = new DelayedSettingsOperation { DelayFirstSettings = false, DelayRefresh = true };
        context.Services.AddSingleton<IServiceConfigurationOperation>(operation);
        var page = context.Render<OperateServiceDetailPage>(p => p.Add(c => c.ServiceName, "first"));
        if (enabled) page.Find($"#service-{editor}-tab").Click();
        var save = SaveAsync(page, editor);
        await page.InvokeAsync(() => operation.FirstSave.SetResult(new() { Succeeded = true, State = "Updated" }));
        await operation.RefreshStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        page.Find("[data-allow-anonymous]").Change(true);
        page.Find("[data-allow-anonymous-write]").Change(true);
        ReplaceReadRoles(page, "draft-reader");
        ReplaceWriteRoles(page, "draft-writer");
        page.Find("[data-protocol='Wms']").Change(true);
        await page.InvokeAsync(() => operation.Refresh.SetResult(Settings("first")));
        await save;

        Assert.True(page.Find("[data-allow-anonymous]").HasAttribute("checked"));
        Assert.True(page.Find("[data-allow-anonymous-write]").HasAttribute("checked"));
        Assert.Equal(["draft-reader"], ReadRolePills(page));
        Assert.Equal(["draft-writer"], WriteRolePills(page));
        Assert.True(page.Find("[data-protocol='Wms']").HasAttribute("checked"));
        Assert.Equal(enabled ? 5 : 0,
            context.Services.GetRequiredService<ConsoleAgentContextRegistry>().Current.Unsaved.ChangedFieldCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AccessReadBackPreservesRoleTypingBeforeBlur(bool enabled)
    {
        using var context = Context(enabled);
        var operation = new DelayedSettingsOperation { DelayFirstSettings = false, DelayRefresh = true };
        context.Services.AddSingleton<IServiceConfigurationOperation>(operation);
        var page = context.Render<OperateServiceDetailPage>(p => p.Add(c => c.ServiceName, "first"));
        if (enabled) page.Find("#service-access-tab").Click();
        ReplaceReadRoles(page, "reader,writer");
        ReplaceWriteRoles(page, "editor,admin");
        await page.Find("[data-save-access]").ClickAsync(new());
        var save = page.Find("[data-console-confirm-accept]").ClickAsync(new());
        await page.InvokeAsync(() => operation.FirstSave.SetResult(new() { Succeeded = true, State = "Updated" }));
        await operation.RefreshStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        AddReadRoles(page, "newer");
        AddWriteRoles(page, "newer");
        await page.InvokeAsync(() => operation.Refresh.SetResult(Settings("first") with
        {
            AllowedRoles = ["reader", "writer"],
            AllowedWriteRoles = ["editor", "admin"]
        }));
        await save;

        Assert.Equal(["newer", "reader", "writer"], ReadRolePills(page));
        Assert.Equal(["admin", "editor", "newer"], WriteRolePills(page));
        Assert.Equal(enabled ? 2 : 0,
            context.Services.GetRequiredService<ConsoleAgentContextRegistry>().Current.Unsaved.ChangedFieldCount);
    }

    [Theory]
    [InlineData(false, "protocols")]
    [InlineData(true, "protocols")]
    [InlineData(false, "access")]
    [InlineData(true, "access")]
    public async Task ReadBackUpdatesSavedPanelAndPreservesOtherPanelDraft(bool enabled, string editor)
    {
        using var context = Context(enabled);
        var operation = new DelayedSettingsOperation { DelayFirstSettings = false, DelayRefresh = true };
        context.Services.AddSingleton<IServiceConfigurationOperation>(operation);
        var page = context.Render<OperateServiceDetailPage>(p => p.Add(c => c.ServiceName, "first"));
        ReplaceReadRoles(page, "submitted-role");
        page.Find("[data-protocol='Wms']").Change(true);
        if (enabled) page.Find($"#service-{editor}-tab").Click();
        var save = SaveAsync(page, editor);
        await page.InvokeAsync(() => operation.FirstSave.SetResult(new() { Succeeded = true, State = "Updated" }));
        await operation.RefreshStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var persisted = editor == "protocols"
            ? Settings("first") with { EnabledProtocols = ["Wms"] }
            : Settings("first") with { AllowedRoles = ["canonical-role"], AllowAnonymous = true };
        await page.InvokeAsync(() => operation.Refresh.SetResult(persisted));
        await save;

        Assert.Equal([editor == "protocols" ? "submitted-role" : "canonical-role"], ReadRolePills(page));
        Assert.Equal(editor == "access", page.Find("[data-allow-anonymous]").HasAttribute("checked"));
        Assert.Equal(editor == "access", page.Find("[data-protocol='FeatureServer']").HasAttribute("checked"));
        Assert.True(page.Find("[data-protocol='Wms']").HasAttribute("checked"));
        Assert.Equal(enabled ? 1 : 0,
            context.Services.GetRequiredService<ConsoleAgentContextRegistry>().Current.Unsaved.ChangedFieldCount);
    }

    [Theory]
    [InlineData(false, "protocols")]
    [InlineData(true, "protocols")]
    [InlineData(false, "access")]
    [InlineData(true, "access")]
    public async Task BothPanelSavesStayDisabledUntilReadBackCompletes(bool enabled, string editor)
    {
        using var context = Context(enabled);
        var operation = new DelayedSettingsOperation { DelayFirstSettings = false, DelayRefresh = true };
        context.Services.AddSingleton<IServiceConfigurationOperation>(operation);
        var page = context.Render<OperateServiceDetailPage>(p => p.Add(c => c.ServiceName, "first"));
        if (enabled) page.Find($"#service-{editor}-tab").Click();
        var save = SaveAsync(page, editor);

        Assert.All(page.FindAll("[data-save-protocols], [data-save-access]"),
            button => Assert.True(button.HasAttribute("disabled")));
        await page.InvokeAsync(() => operation.FirstSave.SetResult(new() { Succeeded = true, State = "Updated" }));
        await operation.RefreshStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.All(page.FindAll("[data-save-protocols], [data-save-access]"),
            button => Assert.True(button.HasAttribute("disabled")));

        page.Find("[data-protocol='Wms']").Change(true);
        ReplaceReadRoles(page, "newer-role");
        await page.InvokeAsync(() => operation.Refresh.SetResult(Settings("first")));
        await save;

        Assert.All(page.FindAll("[data-save-protocols], [data-save-access]"),
            button => Assert.False(button.HasAttribute("disabled")));
        Assert.True(page.Find("[data-protocol='Wms']").HasAttribute("checked"));
        Assert.Equal(["newer-role"], ReadRolePills(page));
    }

    private static string[] ReadRolePills(IRenderedComponent<OperateServiceDetailPage> page) =>
        page.FindAll("[data-allowed-role-pill]").Select(el => el.GetAttribute("data-allowed-role-pill")!).ToArray();

    private static string[] WriteRolePills(IRenderedComponent<OperateServiceDetailPage> page) =>
        page.FindAll("[data-allowed-write-role-pill]").Select(el => el.GetAttribute("data-allowed-write-role-pill")!).ToArray();

    private static void AddReadRoles(IRenderedComponent<OperateServiceDetailPage> page, string roles)
    {
        page.Find("[data-allowed-roles-custom]").Input(roles);
        page.Find("[data-allowed-roles-add]").Click();
    }

    private static void AddWriteRoles(IRenderedComponent<OperateServiceDetailPage> page, string roles)
    {
        page.Find("[data-allowed-write-roles-custom]").Input(roles);
        page.Find("[data-allowed-write-roles-add]").Click();
    }

    private static void ReplaceReadRoles(IRenderedComponent<OperateServiceDetailPage> page, string roles)
    {
        while (page.FindAll("[data-allowed-role-pill] button").Count > 0)
        {
            page.WaitForAssertion(() => page.FindAll("[data-allowed-role-pill] button")[0].Click());
        }
        AddReadRoles(page, roles);
    }

    private static void ReplaceWriteRoles(IRenderedComponent<OperateServiceDetailPage> page, string roles)
    {
        while (page.FindAll("[data-allowed-write-role-pill] button").Count > 0)
        {
            page.WaitForAssertion(() => page.FindAll("[data-allowed-write-role-pill] button")[0].Click());
        }
        AddWriteRoles(page, roles);
    }

    [Fact]
    public Task ServiceDetailShowsLoadingStateUntilServiceReadCompletesInLegacyShell() =>
        AssertServiceDetailLoadingStateAsync(Context(enabled: false));

    [Fact]
    public Task ServiceDetailShowsLoadingStateUntilServiceReadCompletesInV4Shell() =>
        AssertServiceDetailLoadingStateAsync(Context(enabled: true));

    private static async Task AssertServiceDetailLoadingStateAsync(BunitContext context)
    {
        using (context)
        {
            var pending = new TaskCompletionSource<OperateServicesView>(TaskCreationOptions.RunContinuationsAsynchronously);
            context.Services.AddSingleton<IOperateTransitionDataSource>(new PendingServiceDataSource(pending.Task));
            context.Services.AddSingleton<IServiceConfigurationOperation>(new DelayedSettingsOperation { DelayFirstSettings = false });

            var page = context.Render<OperateServiceDetailPage>(p => p.Add(c => c.ServiceName, "missing"));

            Assert.Contains("Loading service", page.Markup);
            Assert.DoesNotContain("Service Not Found", page.Markup);

            await page.InvokeAsync(() => pending.SetResult(new OperateServicesView([], [])));

            page.WaitForAssertion(() => Assert.Contains("Service Not Found", page.Markup));
            Assert.DoesNotContain("Loading service", page.Markup);
        }
    }

    private sealed class PendingServiceDataSource(Task<OperateServicesView> pending) : IOperateTransitionDataSource
    {
        public Task<OperateTransitionWorkspace> GetWorkspaceAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new OperateTransitionWorkspace([], [], [], [], []));
        public Task<OperateConnectionSummary?> FindConnectionAsync(string connectionId, CancellationToken cancellationToken = default) =>
            Task.FromResult<OperateConnectionSummary?>(null);
        public Task<OperateResourceEditPreview?> FindResourceEditAsync(string resourceId, CancellationToken cancellationToken = default) =>
            Task.FromResult<OperateResourceEditPreview?>(null);
        public Task<OperateServiceDetail?> FindServiceAsync(string serviceName, CancellationToken cancellationToken = default) =>
            Task.FromResult<OperateServiceDetail?>(null);
        public Task<OperateServicesView> GetServiceViewAsync(string serviceName, CancellationToken cancellationToken = default) =>
            pending;
    }

    private static BunitContext Context(bool enabled)
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.AddConsoleNotifications();
        context.Services.AddSingleton(new ConsoleV4Options { Enabled = enabled });
        context.Services.AddSingleton<ConsoleAgentContextRegistry>();
        context.Services.AddSingleton<IOperateTransitionDataSource>(new FixedServicesDataSource(
            new("first", "First", "FeatureServer", "Running", "server", [], [], []),
            new("second", "Second", "FeatureServer", "Running", "server", [], [], [])));
        return context;
    }

    private static ServiceSettingsView Settings(string serviceName) => new()
    {
        Bound = true,
        HasAccessPolicy = true,
        MetadataEtag = "\"settings-1\"",
        ServiceName = serviceName,
        AvailableProtocols = ["FeatureServer", "Wms"],
        EnabledProtocols = ["FeatureServer"],
        AllowedRoles = [$"{serviceName}-role"]
    };

    private sealed class DelayedSettingsOperation : IServiceConfigurationOperation
    {
        private readonly UnsupportedServiceConfigurationOperation _unsupported = new();
        public bool DelayFirstSettings { get; init; } = true;
        public bool DelayRefresh { get; init; }
        private int _settingsReads;
        private ServiceSettingsView? _saved;
        public TaskCompletionSource RefreshStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<ServiceSettingsView> Refresh { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<ServiceSettingsView> First { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<ServiceConfigurationResult> FirstSave { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<ServiceConfigurationResult> SecondSave { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<ServiceSettingsView> GetSettingsAsync(string serviceName, CancellationToken cancellationToken = default)
        {
            if (++_settingsReads > 1 && DelayRefresh)
            {
                RefreshStarted.SetResult();
                return Refresh.Task;
            }
            return serviceName == "first" && DelayFirstSettings ? First.Task : Task.FromResult(_saved?.ServiceName == serviceName ? _saved : Settings(serviceName));
        }
        public Task<ServiceConfigurationResult> SetLayerEnabledAsync(ServiceLayerEnableCommand command, CancellationToken cancellationToken = default) =>
            _unsupported.SetLayerEnabledAsync(command, cancellationToken);
        public Task<ServiceConfigurationResult> UpdateProtocolsAsync(ServiceProtocolsCommand command, CancellationToken cancellationToken = default)
        {
            _saved = Settings(command.ServiceName) with { EnabledProtocols = command.EnabledProtocols };
            return command.ServiceName == "first" ? FirstSave.Task : SecondSave.Task;
        }
        public Task<ServiceConfigurationResult> UpdateAccessPolicyAsync(ServiceAccessPolicyCommand command, CancellationToken cancellationToken = default)
        {
            var stored = Settings(command.ServiceName);
            _saved = stored with { AllowedRoles = command.AllowedRoles ?? stored.AllowedRoles };
            return command.ServiceName == "first" ? FirstSave.Task : SecondSave.Task;
        }
        public Task<ServiceConfigurationResult> UpdateMapServerSettingsAsync(ServiceMapServerSettingsCommand command, CancellationToken cancellationToken = default) =>
            _unsupported.UpdateMapServerSettingsAsync(command, cancellationToken);
    }
}
